using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using DotNet.Testcontainers.Networks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Integration.Tests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class GhaylCollectionDefinition : ICollectionFixture<GhaylWebApplicationFactory>
{
    public const string Name = "GhaylIntegration";
}

// The override tests assert the exact contents of the first page of users.
// Other suites populate the root tenant and can push its seeded administrator
// onto later pages. Use the same production-backed factory with its own data.
// The hosts share process-wide Hangfire and audit state, so run them sequentially.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TenantHeaderCollectionDefinition : ICollectionFixture<GhaylWebApplicationFactory>
{
    public const string Name = "TenantHeaderIntegration";
}

// Migration walks every tenant. Keep the bucket and database private to these tests
// and serialize this host with the others that use process-wide Hangfire and audit state.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StorageVisibilityCollectionDefinition : ICollectionFixture<ScannedStorageFixture>
{
    public const string Name = "StorageVisibilityIntegration";
}

public sealed class ScannedStorageFixture : IAsyncLifetime
{
    private const int Port = 3310;

    // The deployment Dockerfile pins the vendor image and runs only clamd. Expired
    // definitions must fail its startup or readiness check, even with a cached image.
    private static readonly string ScannerDirectory = Path.Combine(AppContext.BaseDirectory, "scanner");
    private readonly IFutureDockerImage _image = new ImageFromDockerfileBuilder()
        .WithContextDirectory(ScannerDirectory)
        .WithDockerfileDirectory(ScannerDirectory)
        .WithCleanUp(true)
        .Build();
    private readonly INetwork _network = new NetworkBuilder()
        .WithOption("com.docker.network.bridge.enable_icc", "false")
        .WithOption("com.docker.network.bridge.host_binding_ipv4", IPAddress.Loopback.ToString())
        .WithCleanUp(true)
        .Build();
    private IContainer? _scanner;
    private GhaylWebApplicationFactory? _factory;
    private bool _disposed;

    internal GhaylWebApplicationFactory Factory => _factory ?? throw new InvalidOperationException("Scanner host is unavailable.");

    public async ValueTask InitializeAsync()
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(6));
        var token = deadline.Token;
        try
        {
            await Task.WhenAll(_image.CreateAsync(token), _network.CreateAsync(token));
            _scanner = new ContainerBuilder(_image)
                .WithImagePullPolicy(PullPolicy.Never)
                .WithNetwork(_network)
                .WithPortBinding(Port, true)
                .WithCreateParameterModifier(parameters =>
                {
                    var host = parameters.HostConfig ?? throw new InvalidOperationException("Missing scanner host configuration.");
                    var binding = host.PortBindings?.Single().Value.Single()
                        ?? throw new InvalidOperationException("Missing scanner port binding.");
                    host.PublishAllPorts = false;
                    binding.HostIP = IPAddress.Loopback.ToString();
                    host.ReadonlyRootfs = true;
                    host.CapDrop = ["ALL"];
                    host.SecurityOpt = ["no-new-privileges:true"];
                    host.Tmpfs = new Dictionary<string, string> { ["/tmp"] = "rw,nosuid,nodev,noexec,size=512m,mode=1777" };
                    host.Memory = 3L * 1024 * 1024 * 1024;
                    host.NanoCPUs = 2_000_000_000;
                    host.PidsLimit = 64;
                })
                .WithWaitStrategy(Wait.ForUnixContainer()
                    .UntilContainerIsHealthy(4, wait => wait.WithTimeout(TimeSpan.FromMinutes(3))))
                .WithCleanUp(true)
                .Build();
            await _scanner.StartAsync(token);
            if (_scanner.Hostname is not ("localhost" or "127.0.0.1"))
            {
                throw new InvalidOperationException("The scanner fixture requires a local Docker engine.");
            }

            _factory = new GhaylWebApplicationFactory { ScannerPort = _scanner.GetMappedPublicPort(Port) };
            await _factory.InitializeAsync();

            // Exercise INSTREAM through the host port even for a filtered migration
            // case that intentionally has no eligible object to scan.
            var checks = _factory.Services.GetRequiredService<HealthCheckService>();
            var report = await checks.CheckHealthAsync(check => check.Name == "files-scanner", token);
            if (report.Entries.Count != 1 || report.Status != HealthStatus.Healthy)
            {
                throw new InvalidOperationException("The local upload scanner did not pass its stream probe.");
            }
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        // Stop the host before its scanner, then release the bridge and disposable image.
        // Async using ensures a cleanup failure cannot strand later resources.
        await using var image = _image;
        await using var network = _network;
        await using var scanner = _scanner;
        if (_factory is not null) await _factory.DisposeAsync();
    }
}
