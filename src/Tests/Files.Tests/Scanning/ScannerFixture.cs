using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Scanning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Xunit;

namespace Files.Tests.Scanning;

internal sealed class ScannerFixture : IDisposable
{
    public const string Asset = "11111111111111111111111111111111";
    public const string Attempt = "22222222222222222222222222222222";
    public const string Key = $"staging/tenants/acme/snapshots/{Asset}/{Attempt}/probe.txt";
    public const string Clean = "stream: OK\0";
    public const string Found = "stream: Example.Test-1 FOUND\0";

    private readonly TcpListener _server = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _deadline =
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly IServiceScope _scope;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants =
        Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();

    public ScannerFixture(byte[] payload, int? maxBytes = null, int timeoutSeconds = 5, int slots = 4)
    {
        _deadline.CancelAfter(TimeSpan.FromSeconds(12));
        _server.Start();
        SetTenant("acme");
        var metadata = new StoredObjectMetadata(payload.Length, "text/plain", DateTimeOffset.UnixEpoch, "initial");
        Before = After = metadata;
        Length = payload.LongLength;
        Source = new FragmentedStream(payload);

        Storage.HeadObjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            Reads.Add(call.ArgAt<string>(0));
            return Task.FromResult<StoredObjectMetadata?>(Reads.Count == 1 ? Before : After);
        });
        Storage.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            Reads.Add(call.ArgAt<string>(0));
            return Task.FromResult<FileDownloadResponse?>(new FileDownloadResponse
            {
                FileName = "local-only.txt",
                ContentLength = Length,
                ContentType = MimeType,
                Stream = Source
            });
        });

        var config = Configuration("127.0.0.1");
        config["Files:Scanner:Port"] = ((IPEndPoint)_server.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        config["Files:Scanner:TimeoutSeconds"] = timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        config["Files:Scanner:MaxConcurrentScans"] = slots.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (maxBytes.HasValue) config["Files:Scanner:MaxBytes"] = maxBytes.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => Storage);
        services.AddScoped(_ => _tenants);
        services.AddFileScanning(config, Environment("Production"));
        Provider = services.BuildServiceProvider(validateScopes: true);
        _scope = Provider.CreateScope();
        Scanner = _scope.ServiceProvider.GetRequiredService<IFileScanner>();
    }

    public ServiceProvider Provider { get; }
    public IStorageService Storage { get; } = Substitute.For<IStorageService>();
    public IFileScanner Scanner { get; }
    public List<string> Reads { get; } = [];
    public FragmentedStream Source { get; }
    public StoredObjectMetadata? Before { get; set; }
    public StoredObjectMetadata? After { get; set; }
    public long? Length { get; set; }
    public string MimeType { get; set; } = "text/plain";
    public CancellationToken Token => _deadline.Token;
    public bool HasConnection => _server.Pending();

    public static IHostEnvironment Environment(string name)
    {
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(name);
        return host;
    }

    public static IConfiguration Configuration(string? host = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        if (host is not null) config["Files:Scanner:Host"] = host;
        return config;
    }

    public void SetTenant(string? id)
    {
        _tenants.MultiTenantContext.Returns(
            new MultiTenantContext<AppTenantInfo>(id is null ? null : new AppTenantInfo(id, id)));
    }

    public void StopListener() => _server.Stop();

    public sealed record Capture(bool Complete, byte[] Bytes, int[] Frames);

    public async Task<Capture> ServeAsync(
        string reply, Func<Task>? beforeReply = null, bool fragmentReply = false, Func<Task>? afterReply = null)
    {
        using var peer = await _server.AcceptTcpClientAsync(Token);
        peer.NoDelay = true;
        using var wire = peer.GetStream();
        var command = new byte[10];
        await wire.ReadExactlyAsync(command, Token);
        Assert.Equal("zINSTREAM\0"u8.ToArray(), command);
        var header = new byte[4];
        var frames = new List<int>();
        using var capture = new MemoryStream();
        while (true)
        {
            if (await wire.ReadAsync(header.AsMemory(0, 1), Token) == 0)
            {
                return new Capture(false, capture.ToArray(), frames.ToArray());
            }

            await wire.ReadExactlyAsync(header.AsMemory(1), Token);
            var size = BinaryPrimitives.ReadInt32BigEndian(header);
            if (size == 0) break;
            Assert.InRange(size, 1, 65536);
            Assert.True(capture.Length + size <= 1024 * 1024);
            var data = new byte[size];
            await wire.ReadExactlyAsync(data, Token);
            frames.Add(size);
            await capture.WriteAsync(data, Token);
        }

        if (beforeReply is not null) await beforeReply();
        var response = Encoding.ASCII.GetBytes(reply);
        if (fragmentReply)
        {
            foreach (var value in response)
            {
                await wire.WriteAsync(new byte[] { value }, Token);
                await Task.Delay(2, Token);
            }
        }
        else if (response.Length > 0)
        {
            await wire.WriteAsync(response, Token);
        }

        if (afterReply is not null) await afterReply();
        return new Capture(true, capture.ToArray(), frames.ToArray());
    }

    public void Dispose()
    {
        _deadline.Cancel();
        _server.Dispose();
        _scope.Dispose();
        Provider.Dispose();
        _deadline.Dispose();
        Source.Dispose();
    }

    internal sealed class FragmentedStream(byte[] data) : Stream
    {
        private int _offset;
        public bool Disposed { get; private set; }
        public override bool CanRead => !Disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(197, Math.Min(data.Length - _offset, buffer.Length));
            data.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return ValueTask.FromResult(count);
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
