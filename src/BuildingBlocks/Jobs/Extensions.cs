using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Persistence;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Framework.Jobs;

public static partial class Extensions
{
    public static IServiceCollection AddGhaylJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(HangfireHostRegistration)))
        {
            return services;
        }

        services.AddOptions<HangfireOptions>()
            .BindConfiguration(nameof(HangfireOptions))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        HangfireHostRegistration.Register(services, ConfigureStorage);

        services.AddHostedService<HangfireStaleLockCleanupService>();
        services.Configure<BackgroundJobServerOptions>(ConfigureServer);
        services.AddHangfireServer(ConfigureServer);
        services.TryAddTransient<IJobService, HangfireService>();

        return services;
    }

    public static IApplicationBuilder UseGhaylJobDashboard(this IApplicationBuilder app, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(config);

        var settings = config.GetSection(nameof(HangfireOptions)).Get<HangfireOptions>() ?? new();
        return app.UseHangfireDashboard(settings.Route, new DashboardOptions
        {
            AppPath = "/",
            DisplayStorageConnectionString = false,
            Authorization =
            [
                new HangfireCustomBasicAuthenticationFilter { User = settings.UserName, Pass = settings.Password }
            ]
        });
    }

    private static void ConfigureServer(BackgroundJobServerOptions options)
    {
        options.WorkerCount = 5;
        options.Queues = ["default", "email"];
        options.HeartbeatInterval = TimeSpan.FromSeconds(30);
        options.SchedulePollingInterval = TimeSpan.FromSeconds(30);
    }

    private static CustomException MissingDatabase() =>
        new CustomException("Database options not found.").Localized("Jobs.DatabaseOptionsNotFound");

    private static void ConfigureStorage(IServiceProvider services, IGlobalConfiguration hangfire)
    {
        var database = services.GetService<IConfiguration>()?
            .GetSection(nameof(DatabaseOptions)).Get<DatabaseOptions>();
        if (database is null || string.IsNullOrWhiteSpace(database.Provider))
        {
            throw MissingDatabase();
        }

        var postgres = string.Equals(database.Provider, DbProviders.PostgreSQL, StringComparison.OrdinalIgnoreCase);
        if (!postgres && !string.Equals(database.Provider, DbProviders.MSSQL, StringComparison.OrdinalIgnoreCase))
        {
            var name = database.Provider;
            var safe = name.Length <= 48 && name.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
            throw new CustomException("The configured job storage provider is unsupported.")
                .Localized("Jobs.UnsupportedStorageProvider", safe ? name : "[redacted]");
        }

        if (string.IsNullOrWhiteSpace(database.ConnectionString))
        {
            throw MissingDatabase();
        }

        try
        {
            if (postgres)
            {
                hangfire.UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(database.ConnectionString));
            }
            else
            {
                hangfire.UseSqlServerStorage(database.ConnectionString);
            }
        }
        catch (Exception error) when (error is ArgumentException or FormatException)
        {
            throw MissingDatabase();
        }
    }
}
