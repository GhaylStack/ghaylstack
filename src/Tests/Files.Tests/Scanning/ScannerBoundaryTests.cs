using System.Net;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Scanning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NSubstitute;
using Xunit;
using static Files.Tests.Scanning.ScannerFixture;

namespace Files.Tests.Scanning;

public sealed class ScannerBoundaryTests
{
    [Fact]
    public async Task Only_the_exact_active_tenant_candidate_can_reach_storage()
    {
        using var rig = new ScannerFixture([1]);
        string[] aliases =
        [
            Key.Replace("/acme/", "/other/", StringComparison.Ordinal), Key.Replace("/acme/", "/ACME/", StringComparison.Ordinal),
            Key.Replace("/acme/", "/acme2/", StringComparison.Ordinal), Key.Replace("/acme/", "/acme%2F/", StringComparison.Ordinal),
            Key.Replace("snapshots", "pending", StringComparison.Ordinal), Key.Replace("snapshots", "snapshots/..", StringComparison.Ordinal),
            Key.Replace("/", "\\", StringComparison.Ordinal), Key.Replace("/", "//", StringComparison.Ordinal), "/" + Key,
            Key.Replace(Attempt, Asset, StringComparison.Ordinal).Replace("probe.txt", "receipt.json", StringComparison.Ordinal),
            Key.Replace(Attempt, Asset, StringComparison.Ordinal), Key.Replace(Attempt, new string('0', 32), StringComparison.Ordinal),
            Key.Replace(Attempt, new string('A', 32), StringComparison.Ordinal), Key + ".", Key + "/extra",
            Key.Replace("staging", "private", StringComparison.Ordinal), "https://example.invalid/" + Key
        ];
        foreach (var key in aliases)
        {
            Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(key, rig.Token));
        }

        rig.SetTenant(null);
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        rig.SetTenant("other");
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.Empty(rig.Reads);
        Assert.False(rig.HasConnection);
    }

    [Fact]
    public async Task Invalid_digest_or_pre_cancelled_call_performs_no_io()
    {
        using var rig = new ScannerFixture([1]);
        var scanner = Assert.IsAssignableFrom<IContentBoundFileScanner>(rig.Scanner);
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, ReadOnlyMemory<byte>.Empty, rig.Token));
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, new byte[33], rig.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scanner.ScanAsync(Key, new CancellationToken(canceled: true)).AsTask());
        Assert.Empty(rig.Reads);
        Assert.False(rig.HasConnection);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3)]
    public async Task Bad_size_never_opens_storage_or_socket(int size)
    {
        using var rig = new ScannerFixture([1, 2], maxBytes: 2);
        rig.Before = rig.Before! with { SizeBytes = size };
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.Single(rig.Reads);
        Assert.False(rig.HasConnection);
    }

    [Theory]
    [InlineData("application/json", 1)]
    [InlineData("text/plain", 2)]
    public async Task Inconsistent_download_metadata_disposes_stream_before_connect(string type, int length)
    {
        using var rig = new ScannerFixture([1]) { MimeType = type, Length = length };
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True(rig.Source.Disposed);
        Assert.False(rig.HasConnection);
    }

    [Fact]
    public async Task Missing_or_failed_provider_never_exposes_an_exception()
    {
        using var rig = new ScannerFixture([1]) { Before = null };
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        rig.Storage.HeadObjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<StoredObjectMetadata?>(new IOException("sensitive detail")));
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.False(rig.HasConnection);
    }

    [Fact]
    public async Task Stalled_storage_cannot_bypass_the_overall_deadline()
    {
        using var rig = new ScannerFixture([1], timeoutSeconds: 1);
        var held = new TaskCompletionSource<StoredObjectMetadata?>(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Storage.HeadObjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(held.Task);
        try
        {
            var result = await rig.Scanner.ScanAsync(Key, rig.Token).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(5), rig.Token);
            Assert.Equal(ScanStatus.ScanFailed, result);
            Assert.False(rig.HasConnection);
        }
        finally
        {
            held.TrySetResult(null);
        }
    }

    [Theory]
    [InlineData("Production", ScanStatus.ScanFailed)]
    [InlineData("Staging", ScanStatus.ScanFailed)]
    [InlineData("", ScanStatus.ScanFailed)]
    [InlineData(null, ScanStatus.ScanFailed)]
    [InlineData("Testing", ScanStatus.Clean)]
    [InlineData("Development", ScanStatus.Clean)]
    public async Task Only_known_local_environments_allow_an_absent_scanner(string? name, ScanStatus expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFileScanning(Configuration(), name is null ? null : ScannerFixture.Environment(name));
        using var root = services.BuildServiceProvider();
        var result = await root.GetRequiredService<IFileScanner>().ScanAsync(Key, TestContext.Current.CancellationToken);
        Assert.Equal(expected, result);
        if (expected == ScanStatus.ScanFailed)
        {
            var checks = await root.GetRequiredService<HealthCheckService>()
                .CheckHealthAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HealthStatus.Unhealthy, checks.Entries["files-scanner"].Status);
        }
    }

    [Fact]
    public async Task Missing_scanner_without_a_confirmed_local_host_fails_closed()
    {
        var ct = TestContext.Current.CancellationToken;
        var scanner = new NoOpFileScanner();
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, ct));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await scanner.ScanAsync(Key, canceled.Token));
    }

    [Fact]
    public async Task Local_permission_does_not_survive_host_or_scanner_reconfiguration()
    {
        var ct = TestContext.Current.CancellationToken;
        var environment = ScannerFixture.Environment("Development");
        var settings = Configuration();
        using var services = new ServiceCollection().AddFileScanning(settings, environment).BuildServiceProvider();
        var scanner = services.GetRequiredService<IFileScanner>();
        Assert.Equal(ScanStatus.Clean, await scanner.ScanAsync(Key, ct));
        environment.EnvironmentName.Returns("Production");
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, ct));
        environment.EnvironmentName.Returns("Development");
        settings["Files:Scanner:Host"] = "localhost";
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, ct));
    }

    [Fact]
    public async Task Production_rejects_even_a_factory_providing_the_builtin_noop()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFileScanner, NoOpFileScanner>();
        services.AddSingleton<IFileScanner>(_ => new NoOpFileScanner());
        services.AddFileScanning(Configuration(), ScannerFixture.Environment("Production"));
        using var root = services.BuildServiceProvider();
        var scanner = Assert.Single(root.GetServices<IFileScanner>());
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Custom_scanner_and_lifetime_are_preserved()
    {
        var services = new ServiceCollection();
        var custom = Substitute.For<IFileScanner>();
        services.AddScoped(_ => custom);
        services.AddFileScanning(Configuration("scanner"), ScannerFixture.Environment("Production"));
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        Assert.Same(custom, Assert.Single(scope.ServiceProvider.GetServices<IFileScanner>()));
        Assert.Throws<InvalidOperationException>(() => root.GetRequiredService<IFileScanner>());
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData(null)]
    public async Task Configured_scanner_without_storage_reports_unhealthy(string? environment)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFileScanning(Configuration("127.0.0.1"),
            environment is null ? null : ScannerFixture.Environment(environment));
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IFileScanner>();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, token));
        var report = await root.GetRequiredService<HealthCheckService>().CheckHealthAsync(token);
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["files-scanner"].Status);
    }

    [Fact]
    public void Builtin_scanner_is_scoped()
    {
        using var rig = new ScannerFixture([1]);
        using var scope = rig.Provider.CreateScope();
        Assert.NotSame(rig.Scanner, scope.ServiceProvider.GetRequiredService<IFileScanner>());
        Assert.Throws<InvalidOperationException>(() => rig.Provider.GetRequiredService<IFileScanner>());
    }

    [Theory]
    [InlineData("Host", "scanner.example.invalid")]
    [InlineData("Host", "http://scanner:3310")]
    [InlineData("Host", "scanner.")]
    [InlineData("Host", "169.254.169.254")]
    [InlineData("Host", "192.0.2.1")]
    [InlineData("Host", "172.32.0.1")]
    [InlineData("Host", "0.0.0.0")]
    [InlineData("Host", "127.1")]
    [InlineData("Host", "::ffff:127.0.0.1")]
    [InlineData("Host", "fe80::1")]
    [InlineData("Port", "0")]
    [InlineData("Port", "65536")]
    [InlineData("MaxBytes", "0")]
    [InlineData("MaxBytes", "1073741825")]
    [InlineData("TimeoutSeconds", "301")]
    [InlineData("TimeoutSeconds", "forever")]
    [InlineData("MaxConcurrentScans", "33")]
    public async Task Malformed_configuration_cannot_enable_a_bypass_even_in_testing(string field, string value)
    {
        var config = Configuration("scanner");
        config["Files:Scanner:" + field] = value;
        Assert.Null(ClamAvConnectionSettings.Parse(config.GetSection("Files:Scanner")));
        var services = new ServiceCollection();
        services.AddFileScanning(config, ScannerFixture.Environment("Testing"));
        using var root = services.BuildServiceProvider();
        var scanner = root.GetRequiredService<IFileScanner>();
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Single_compose_alias_requires_all_private_answers_and_pins_one_ip()
    {
        var section = Configuration("scanner").GetSection("Files:Scanner");
        Assert.NotNull(ClamAvConnectionSettings.Parse(section));
        IPAddress[] good = [IPAddress.Parse("172.16.2.3"), IPAddress.Parse("fd00::1"), IPAddress.Parse("10.4.0.1")];
        Assert.Equal(good[0], ClamAvConnectionSettings.SelectPrivateEndpoint(good, 3310).Address);
        Assert.Throws<InvalidOperationException>(() => ClamAvConnectionSettings.SelectPrivateEndpoint([], 3310));
        Assert.Throws<InvalidOperationException>(() =>
            ClamAvConnectionSettings.SelectPrivateEndpoint([.. good, IPAddress.Parse("192.0.2.1")], 3310));
    }

    [Theory]
    [InlineData(Clean, HealthStatus.Healthy)]
    [InlineData(Found, HealthStatus.Unhealthy)]
    [InlineData("PONG\0", HealthStatus.Unhealthy)]
    public async Task Ready_probe_uses_only_a_synthetic_byte(string reply, HealthStatus expected)
    {
        using var rig = new ScannerFixture([9, 8, 7]);
        var receiver = rig.ServeAsync(reply);
        var report = await rig.Provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Tags.Contains("ready"), rig.Token);
        var entry = report.Entries["files-scanner"];
        Assert.Equal(expected, entry.Status);
        Assert.Null(entry.Exception);
        Assert.Empty(entry.Data);
        Assert.Equal(new byte[] { 0x41 }, (await receiver).Bytes);
        Assert.Empty(rig.Reads);
    }
}
