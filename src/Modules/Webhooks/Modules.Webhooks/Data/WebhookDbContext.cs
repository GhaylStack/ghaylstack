using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Webhooks.Data;

public sealed class WebhookDbContext(
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    DbContextOptions<WebhookDbContext> options,
    IOptions<DatabaseOptions> settings,
    IHostEnvironment environment)
    : BaseDbContext(multiTenantContextAccessor, options, settings, environment)
{
    internal const string Schema = "webhooks";

    public DbSet<WebhookSubscription> Subscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> Deliveries => Set<WebhookDelivery>();

    internal static async Task<PagedResponse<T>> ReadPageAsync<T>(
        IQueryable<T> rows, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var count = await rows.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var offset = ((long)pageNumber - 1) * pageSize;
        var pages = count / pageSize + (count % pageSize == 0 ? 0 : 1);

        return new PagedResponse<T>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = count,
            TotalPages = (int)Math.Min(pages, int.MaxValue),
            Items = offset >= count || offset > int.MaxValue
                ? []
                : await rows.Skip((int)offset).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false)
        };
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new WebhookSubscriptionConfiguration());
        modelBuilder.ApplyConfiguration(new WebhookDeliveryConfiguration());
        base.OnModelCreating(modelBuilder);
    }
}
