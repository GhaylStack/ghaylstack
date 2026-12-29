using GhaylStack.Framework.Mailing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;

namespace GhaylStack.Framework.Mailing;

public static class Extensions
{
    public static IServiceCollection AddGhaylMailing(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(entry => entry.ServiceType == typeof(MailingRegistration)))
        {
            return services;
        }

        services.AddOptions<MailOptions>()
            .BindConfiguration(nameof(MailOptions))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton<ISendGridClient>(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<MailOptions>>();
            var key = settings.Value.SendGrid?.ApiKey;
            // The string constructor rejects an empty key. Keep the client uncredentialed
            // until the transport's missing-configuration guard rejects delivery.
            return string.IsNullOrWhiteSpace(key)
                ? new SendGridClient(new SendGridClientOptions())
                : new SendGridClient(key);
        });

        services.TryAddTransient<IMailService>(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<MailOptions>>();
            if (settings.Value.UseSendGrid)
            {
                return new SendGridMailService(settings, provider.GetRequiredService<ISendGridClient>(),
                    provider.GetRequiredService<ILogger<SendGridMailService>>());
            }

            return new SmtpMailService(settings, provider.GetRequiredService<ILogger<SmtpMailService>>());
        });

        return services.AddSingleton(MailingRegistration.Instance);
    }

    private sealed class MailingRegistration
    {
        internal static MailingRegistration Instance { get; } = new();
    }
}
