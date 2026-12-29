using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Persistence.Inteceptors;
using GhaylStack.Framework.Shared.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class PersistenceRegistrationTests
{
    private const string Target = "Host=localhost;Database=RegistrationTarget";

    [Fact]
    public void DatabaseRegistrationKeepsOverridesAndAttachesEachInterceptorOncePerScope()
    {
        var configuration = Configuration("POSTGRESQL");
        var clock = Substitute.For<TimeProvider>();
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton(Substitute.For<ICurrentUser>());
        services.AddSingleton(Substitute.For<IPublisher>());
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddLogging();
        services.AddGhaylDatabaseOptions(configuration);
        services.AddGhaylDbContext<DbContext>();

        using var app = services.BuildServiceProvider(validateScopes: true);
        app.GetRequiredService<TimeProvider>().ShouldBeSameAs(clock);
        app.GetServices<IHostedService>().OfType<DatabaseOptionsStartupLogger>().Count().ShouldBe(1);

        using var first = app.CreateScope();
        using var second = app.CreateScope();
        var scope = first.ServiceProvider;
        var settings = scope.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        settings.ConnectionString.ShouldBe(Target);
        var owner = scope.GetRequiredService<IScopedDbConnectionProvider>();
        var store = scope.GetRequiredService<DbContext>();
        store.Database.GetDbConnection().ShouldBeSameAs(owner.GetConnection(settings.Provider, Target));
        store.Database.GetDbConnection().ShouldNotBeSameAs(
            second.ServiceProvider.GetRequiredService<DbContext>().Database.GetDbConnection());

        var interceptors = scope.GetRequiredService<DbContextOptions<DbContext>>()
            .FindExtension<CoreOptionsExtension>()!.Interceptors!.ToArray();
        interceptors.OfType<AuditableEntitySaveChangesInterceptor>().Count().ShouldBe(1);
        interceptors.OfType<DomainEventsInterceptor>().Count().ShouldBe(1);
        interceptors.OfType<AmbientDbTransactionRegistry>().Single()
            .ShouldBeSameAs(scope.GetRequiredService<AmbientDbTransactionRegistry>());
    }

    [Fact]
    public async Task EmptyProviderFailsStartupValidation()
    {
        var services = new ServiceCollection().AddGhaylDatabaseOptions(Configuration(" "));
        using var app = services.BuildServiceProvider();
        var validator = app.GetRequiredService<IAsyncStartupValidator>();
        var token = TestContext.Current.CancellationToken;
        await Should.ThrowAsync<OptionsValidationException>(async () => await validator.ValidateAsync(token).ConfigureAwait(false));
    }

    [Fact]
    public async Task StartupLogContainsProviderOnly()
    {
        var token = TestContext.Current.CancellationToken;
        var settings = Options.Create(new DatabaseOptions { Provider = "MSSQL", ConnectionString = Target });
        var logger = Substitute.For<ILogger<DatabaseOptionsStartupLogger>>();
        logger.IsEnabled(LogLevel.Information).Returns(true);
        var hosted = new DatabaseOptionsStartupLogger(logger, settings);
        await hosted.StartAsync(token);
        await hosted.StopAsync(token);

        var fields = logger.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .GetArguments().Select(value => value?.ToString() ?? string.Empty).ToArray();
        fields.ShouldContain(text => text.Contains("MSSQL", StringComparison.Ordinal));
        fields.ShouldNotContain(text => text.Contains("RegistrationTarget", StringComparison.Ordinal));
    }

    private static IConfiguration Configuration(string provider)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseOptions:Provider"] = provider,
            ["DatabaseOptions:ConnectionString"] = Target,
            ["DatabaseOptions:MigrationsAssembly"] = "Synthetic.Migrations"
        }).Build();
}
