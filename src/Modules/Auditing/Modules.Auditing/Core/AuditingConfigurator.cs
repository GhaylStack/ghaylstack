using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Auditing;

public sealed class AuditingConfigurator(
    IAuditPublisher publisher,
    IAuditSerializer serializer,
    IEnumerable<IAuditEnricher> enrichers) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Resolve the full sequence before replacing the facade's configuration.
        var ordered = enrichers.ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        Audit.Configure(publisher, serializer, ordered);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
