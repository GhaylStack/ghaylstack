using System.Data.Common;
using System.Net;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using GhaylStack.Modules.Catalog.Features.v1.Brands.CreateBrand;
using GhaylStack.Modules.Catalog.Localization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Catalog.Tests.Acceptance;

public sealed class BrandCreationContractTests
{
    private const string First = "catalog-a";
    private const string Second = "catalog-b";
    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Handler_has_one_public_context_dependency_and_implements_the_command_contract()
    {
        var type = typeof(CreateBrandCommandHandler);
        Assert.True(type.IsPublic);
        Assert.True(type.IsSealed);
        var constructor = Assert.Single(type.GetConstructors());
        var parameter = Assert.Single(constructor.GetParameters());
        Assert.Equal("dbContext", parameter.Name);
        Assert.Equal(typeof(CatalogDbContext), parameter.ParameterType);
        Assert.Contains(typeof(Mediator.ICommandHandler<CreateBrandCommand, Guid>), type.GetInterfaces());
    }

    [Theory]
    [InlineData("  North / Star 7  ", "North / Star 7", "north-star-7", null, null, null, null)]
    [InlineData("\t--A  b...7--\r", "--A  b...7--", "a-b-7", " \t ", "", "  ", "")]
    [InlineData("  نجم / الشمال ٧ ", "نجم / الشمال ٧", "نجم-الشمال-٧", "  وصف  أول ", "وصف  أول", " text://x#7 ", "text://x#7")]
    [InlineData(" École + ٤! ", "École + ٤!", "école-٤", "\nLine 1\nLine 2\t", "Line 1\nLine 2", " not a URL ", "not a URL")]
    [InlineData(" -!#... ", "-!#...", "", null, null, "", "")]
    public async Task Creates_one_live_brand_with_the_generated_identity_and_normalized_fields(
        string input, string name, string slug, string? description, string? storedDescription, string? logo, string? storedLogo)
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        var handler = new CreateBrandCommandHandler(dbContext: db);
        var start = DateTime.UtcNow;
        Guid id = await handler.Handle(new CreateBrandCommand(input, description, logo), scope.Token);
        var finish = DateTime.UtcNow;

        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(7, id.Version);
        Assert.Equal(scope.Token, Assert.Single(probe.Read.Tokens));
        Assert.Equal(scope.Token, Assert.Single(probe.Saves));
        Assert.Equal(1, probe.Completions);
        string query = Assert.Single(probe.Read.Queries);
        Assert.Contains("Slug", query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TenantId", query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsDeleted", query, StringComparison.OrdinalIgnoreCase);
        Assert.True(query.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
            || query.Contains("LIMIT 1", StringComparison.OrdinalIgnoreCase), query);

        var tracked = Assert.Single(db.ChangeTracker.Entries<Brand>());
        Assert.Equal(EntityState.Unchanged, tracked.State);
        Assert.Equal(id, tracked.Entity.Id);
        Assert.Equal(DateTimeKind.Utc, tracked.Entity.CreatedAtUtc.Kind);
        Assert.InRange(tracked.Entity.CreatedAtUtc, start, finish);
        await using var verify = store.Open();
        var row = await verify.Brands.SingleAsync(TestToken);
        Assert.Equal(id, row.Id);
        Assert.Equal(First, verify.Entry(row).Property<string>("TenantId").CurrentValue);
        Assert.Equal(name, row.Name);
        Assert.Equal(slug, row.Slug);
        Assert.Equal(storedDescription, row.Description);
        Assert.Equal(storedLogo, row.LogoUrl);
        Assert.Equal(tracked.Entity.CreatedAtUtc.Ticks, row.CreatedAtUtc.Ticks);
        Assert.Null(row.UpdatedAtUtc);
        Assert.False(row.IsDeleted);
        Assert.Null(row.DeletedOnUtc);
        Assert.Null(row.DeletedBy);
    }

    [Theory]
    [InlineData("North / Star 7", " NORTH---STAR 7! ")]
    [InlineData("نجم-٧", "\tنجم...٧ ")]
    [InlineData("!!", " ?-# ")]
    [InlineData("Exact", "Exact")]
    public async Task Existing_live_slug_fails_with_the_original_request_name_and_no_write(string existing, string input)
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        Guid original = await CreateAsync(store, First, new(existing, "kept", "old logo"));
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new(input, "changed", "new logo"), TestToken);
        var error = await Assert.ThrowsAsync<CustomException>(() => pending.AsTask());

        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Empty(error.ErrorMessages);
        Assert.Equal("Catalog.BrandNameAlreadyExists", error.MessageKey);
        Assert.Equal(typeof(CatalogResources), error.ResourceSource);
        Assert.Equal(input, Assert.IsType<string>(Assert.Single(error.MessageArgs)));
        Assert.Equal($"A brand with name '{input}' already exists.", error.Message);
        Assert.Single(probe.Read.Tokens);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<Brand>());

        await using var verify = store.Open();
        var row = await verify.Brands.SingleAsync(TestToken);
        Assert.Equal(original, row.Id);
        Assert.Equal(existing, row.Name);
        Assert.Equal("kept", row.Description);
        Assert.Equal("old logo", row.LogoUrl);
        Assert.Null(row.UpdatedAtUtc);
        Assert.False(row.IsDeleted);
    }

    [Fact]
    public async Task Canonically_equivalent_text_and_different_digit_scripts_remain_distinct()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var inputs = new[] { "Café", "Cafe\u0301", "North 7", "North ٧" };
        var ids = new HashSet<Guid>();
        foreach (string input in inputs)
        {
            Assert.True(ids.Add(await CreateAsync(store, First, new(input))));
        }

        await using var verify = store.Open();
        var values = await verify.Brands.ToDictionaryAsync(b => b.Name, b => b.Slug, TestToken);
        Assert.Equal(inputs.Length, values.Count);
        Assert.Equal("café", values[inputs[0]]);
        Assert.Equal("cafe", values[inputs[1]]);
        Assert.Equal("north-7", values[inputs[2]]);
        Assert.Equal("north-٧", values[inputs[3]]);
    }

    [Fact]
    public async Task Tenant_context_and_generated_identity_win_over_unbound_client_fields()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var other = await CreateAsync(store, Second, new("Red / Rose", "other"));
        var body = JsonSerializer.Serialize(new
        {
            Name = " RED--Rose ",
            Description = "own",
            TenantId = Second,
            Id = other,
            CreatedBy = "client",
            IsDeleted = true
        });
        var command = Assert.IsType<CreateBrandCommand>(JsonSerializer.Deserialize<CreateBrandCommand>(body));
        Guid mine = await CreateAsync(store, First, command);
        Assert.NotEqual(other, mine);
        await AssertTenantAsync(store, First, mine, "own");
        await AssertTenantAsync(store, Second, other, "other");
    }

    [Fact]
    public async Task A_deleted_predecessor_stays_deleted_when_its_slug_is_reused()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var oldId = await CreateAsync(store, First, new("Old Star", "before"));
        var deletedOn = new DateTimeOffset(2025, 10, 4, 10, 0, 0, TimeSpan.Zero);
        await using var predecessor = store.Open();
        var old = await predecessor.Brands.SingleAsync(TestToken);
        var entry = predecessor.Entry(old);
        entry.Property(b => b.IsDeleted).CurrentValue = true;
        entry.Property(b => b.DeletedOnUtc).CurrentValue = deletedOn;
        entry.Property(b => b.DeletedBy).CurrentValue = "fixture-user";
        await predecessor.SaveChangesAsync(TestToken);

        var nextId = await CreateAsync(store, First, new("OLD---Star", "after"));
        Assert.NotEqual(oldId, nextId);
        await AssertTenantAsync(store, First, nextId, "after");
        var values = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.ChangeTracking.PropertyValues>(
            await entry.GetDatabaseValuesAsync(TestToken));
        Assert.Equal(oldId, values.GetValue<Guid>(nameof(Brand.Id)));
        Assert.Equal(First, values.GetValue<string>("TenantId"));
        Assert.Equal("before", values.GetValue<string>(nameof(Brand.Description)));
        Assert.True(values.GetValue<bool>(nameof(Brand.IsDeleted)));
        Assert.Equal(deletedOn, values.GetValue<DateTimeOffset?>(nameof(Brand.DeletedOnUtc)));
        Assert.Equal("fixture-user", values.GetValue<string>(nameof(Brand.DeletedBy)));
    }

    [Fact]
    public async Task A_missing_tenant_cannot_reveal_another_tenants_conflict_or_create_a_row()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var owner = await CreateAsync(store, Second, new("Shadow", "other"));
        await using var baseline = store.Open(null);
        var contextFailure = await Record.ExceptionAsync(() =>
            baseline.Brands.AnyAsync(brand => brand.Slug == "shadow", TestToken));
        Assert.NotNull(contextFailure);

        var probe = new Probe();
        await using var missing = store.Open(null, probe);
        var pending = new CreateBrandCommandHandler(missing).Handle(new("SHADOW"), TestToken);
        var error = await Record.ExceptionAsync(() => pending.AsTask());
        Assert.IsType(contextFailure.GetType(), error);
        Assert.False(error is CustomException { StatusCode: HttpStatusCode.Conflict });
        Assert.Empty(probe.Saves);
        Assert.Empty(missing.ChangeTracker.Entries<Brand>());
        await AssertTenantAsync(store, Second, owner, "other");
    }

    [Fact]
    public async Task An_incompatible_pending_tenant_is_rejected_by_the_context_without_a_partial_commit()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        await using var db = store.Open();
        var foreign = db.Brands.Add(Brand.Create("Foreign", null, null));
        foreign.Property<string>("TenantId").CurrentValue = Second;

        var pending = new CreateBrandCommandHandler(db).Handle(new("Own"), TestToken);
        await Assert.ThrowsAsync<MultiTenantException>(() => pending.AsTask());
        await AssertEmptyAsync(store);
        await using var other = store.Open(Second);
        Assert.False(await other.Brands.AnyAsync(TestToken));
    }

    [Fact]
    public async Task Null_command_fails_asynchronously_before_cancellation_or_database_access()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(command: null!, cancellationToken: new(true));
        await Assert.ThrowsAsync<ArgumentNullException>("command", () => pending.AsTask());
        Assert.Empty(probe.Read.Tokens);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<Brand>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n\u2003")]
    public async Task Invalid_direct_name_precedes_cancellation_without_tracking_or_database_work(string? name)
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new(name!), new(true)).AsTask();
        if (name is null)
        {
            await Assert.ThrowsAsync<ArgumentNullException>(nameof(name), () => pending);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(nameof(name), () => pending);
        }

        Assert.Empty(probe.Read.Tokens);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<Brand>());
    }

    [Fact]
    public async Task A_null_context_is_only_observed_after_argument_validation()
    {
        var handler = new CreateBrandCommandHandler(null!);
        var missing = handler.Handle(null!, TestToken);
        await Assert.ThrowsAsync<ArgumentNullException>("command", () => missing.AsTask());
        var blank = handler.Handle(new("  "), TestToken);
        await Assert.ThrowsAsync<ArgumentException>("name", () => blank.AsTask());
        var valid = handler.Handle(new("Valid"), TestToken);
        await Assert.ThrowsAsync<NullReferenceException>(() => valid.AsTask());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    public async Task Request_validation_requires_a_nonblank_name(string? name)
    {
        var result = await new CreateBrandCommandValidator().ValidateAsync(new CreateBrandCommand(name!), TestToken);
        Assert.False(result.IsValid);
        Assert.All(result.Errors, failure => Assert.Equal(nameof(CreateBrandCommand.Name), failure.PropertyName));
    }

    [Fact]
    public async Task Validator_measures_each_original_field_before_trimming_and_reports_in_contract_order()
    {
        var validator = new CreateBrandCommandValidator();
        var atLimit = new CreateBrandCommand(new string('N', 128), new string('D', 1024), new string('L', 512));
        Assert.True((await validator.ValidateAsync(atLimit, TestToken)).IsValid);
        Assert.True((await validator.ValidateAsync(new CreateBrandCommand("!"), TestToken)).IsValid);
        var over = atLimit with
        {
            Name = " " + atLimit.Name,
            Description = atLimit.Description + " ",
            LogoUrl = atLimit.LogoUrl + " "
        };
        var invalid = await validator.ValidateAsync(over, TestToken);
        Assert.Equal(new[] { "Name", "Description", "LogoUrl" }, invalid.Errors.Select(e => e.PropertyName));

        using var store = await Store.StartAsync().ConfigureAwait(true);
        var id = await CreateAsync(store, First, over);
        await using var verify = store.Open();
        var stored = await verify.Brands.SingleAsync(TestToken);
        Assert.Equal(id, stored.Id);
        Assert.Equal(atLimit.Name, stored.Name);
        Assert.Equal(atLimit.Description, stored.Description);
        Assert.Equal(atLimit.LogoUrl, stored.LogoUrl);
    }

    [Fact]
    public async Task Pre_cancelled_valid_work_never_writes()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        var token = new CancellationToken(true);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Test"), token);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.AsTask());
        Assert.Equal(token, error.CancellationToken);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<Brand>());
        await AssertEmptyAsync(store);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_at_the_read_or_save_boundary_preserves_the_received_token(bool atSave)
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        var probe = new Probe();
        if (atSave)
        {
            probe.BeforeSave = _ => scope.CancelAsync();
        }
        else
        {
            probe.Read.BeforeRead = scope.Cancel;
        }

        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Cancel"), scope.Token);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.AsTask());
        Assert.Equal(scope.Token, error.CancellationToken);
        Assert.Equal(scope.Token, Assert.Single(probe.Read.Tokens));
        if (atSave)
        {
            Assert.Equal(scope.Token, Assert.Single(probe.Saves));
        }
        else
        {
            Assert.Empty(probe.Saves);
            Assert.Empty(db.ChangeTracker.Entries<Brand>());
        }

        Assert.Equal(0, probe.Completions);
        await AssertEmptyAsync(store);
    }

    [Fact]
    public async Task A_failed_lookup_preserves_the_original_failure_and_never_attempts_a_write()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var failure = new InvalidOperationException("Read failed");
        var probe = new Probe();
        probe.Read.BeforeRead = () => throw failure;
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Lookup"), TestToken);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => pending.AsTask()));
        Assert.Single(probe.Read.Tokens);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries<Brand>());
        await AssertEmptyAsync(store);
    }

    [Fact]
    public async Task An_unrelated_save_failure_is_neither_retried_nor_mapped_to_a_conflict()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var failure = new DbUpdateException("Storage unavailable");
        var probe = new Probe { BeforeSave = _ => Task.FromException(failure) };
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Storage"), TestToken);
        Assert.Same(failure, await Assert.ThrowsAsync<DbUpdateException>(() => pending.AsTask()));
        Assert.Single(probe.Read.Tokens);
        Assert.Single(probe.Saves);
        Assert.Equal(0, probe.Completions);
        await AssertEmptyAsync(store);
    }

    [Fact]
    public async Task The_result_waits_for_the_asynchronous_save_to_finish()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new Probe
        {
            BeforeSave = token =>
            {
                entered.SetResult();
                return release.Task.WaitAsync(token);
            }
        };
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Wait"), TestToken).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestToken);
            Assert.False(pending.IsCompleted);
            await AssertEmptyAsync(store);
        }
        finally
        {
            release.TrySetResult();
        }

        var id = await pending.ConfigureAwait(true);
        Assert.Equal(1, probe.Completions);
        await AssertTenantAsync(store, First, id, null);
    }

    [Fact]
    public async Task A_save_includes_pending_work_and_a_later_call_observes_the_commit()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        var unrelated = Brand.Create("Pending", null, null);
        db.Brands.Add(unrelated);
        var handler = new CreateBrandCommandHandler(db);
        var id = await handler.Handle(new("New Brand"), TestToken);
        var next = handler.Handle(new("NEW / BRAND"), TestToken);
        var error = await Assert.ThrowsAsync<CustomException>(() => next.AsTask());

        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal(2, probe.Read.Tokens.Count);
        Assert.Single(probe.Saves);
        Assert.Equal(1, probe.Completions);
        Assert.Equal(EntityState.Unchanged, db.Entry(unrelated).State);
        await using var verify = store.Open();
        var saved = await verify.Brands.ToDictionaryAsync(b => b.Id, b => b.Slug, TestToken);
        Assert.Equal(2, saved.Count);
        Assert.Equal("pending", saved[unrelated.Id]);
        Assert.Equal("new-brand", saved[id]);
    }

    [Fact]
    public async Task An_unsaved_local_match_is_not_a_lookup_hit_and_the_whole_save_is_atomic_in_sqlite()
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        var probe = new Probe();
        await using var db = store.Open(First, probe);
        db.Brands.Add(Brand.Create("Local Star", "pending", null));
        var pending = new CreateBrandCommandHandler(db).Handle(new("LOCAL---Star"), TestToken);
        await AssertUniqueFailureAsync(pending);
        Assert.Single(probe.Read.Tokens);
        Assert.Single(probe.Saves);
        await AssertEmptyAsync(store);
    }

    [Theory]
    [InlineData(First)]
    [InlineData(Second)]
    public async Task A_writer_committing_between_lookup_and_save_competes_only_in_its_own_tenant(string interloper)
    {
        using var store = await Store.StartAsync().ConfigureAwait(true);
        Guid winner = Guid.Empty;
        var probe = new Probe
        {
            BeforeSave = async _ => winner = await CreateAsync(store, interloper, new("RACE / 1", "first commit")).ConfigureAwait(true)
        };
        await using var db = store.Open(First, probe);
        var pending = new CreateBrandCommandHandler(db).Handle(new("Race---1", "second commit"), TestToken);
        if (interloper == First)
        {
            await AssertUniqueFailureAsync(pending);
            Assert.Equal(0, probe.Completions);
        }
        else
        {
            var id = await pending.ConfigureAwait(true);
            Assert.NotEqual(winner, id);
            Assert.Equal(1, probe.Completions);
            await AssertTenantAsync(store, First, id, "second commit");
        }

        Assert.NotEqual(Guid.Empty, winner);
        Assert.Single(probe.Read.Tokens);
        Assert.Single(probe.Saves);
        await AssertTenantAsync(store, interloper, winner, "first commit");
    }

    [Fact]
    public async Task PostgreSql_model_limits_uniqueness_to_live_slugs_within_a_tenant()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql("Host=localhost;Database=brand_contract")
            .Options;
        await using var db = Context(First, options);
        var entity = db.Model.FindEntityType(typeof(Brand))!;
        Assert.Equal("Brands", entity.GetTableName());
        Assert.Equal("catalog", entity.GetSchema());
        Assert.Equal(nameof(Brand.Id), Assert.Single(entity.FindPrimaryKey()!.Properties).Name);
        Assert.False(entity.FindProperty("TenantId")!.IsNullable);
        foreach (var (property, length, optional) in new[]
        {
            ("Name", 128, false),
            ("Slug", 160, false),
            ("Description", 1024, true),
            ("LogoUrl", 512, true),
            ("DeletedBy", 64, true)
        })
        {
            var column = entity.FindProperty(property)!;
            Assert.Equal(length, column.GetMaxLength());
            Assert.Equal(optional, column.IsNullable);
        }

        var index = Assert.Single(entity.GetIndexes(), i => i.GetDatabaseName() == "IX_Brands_Slug");
        Assert.True(index.IsUnique);
        Assert.Equal(new[] { "Slug", "TenantId" }, index.Properties.Select(p => p.Name));
        Assert.Contains("IsDeleted", index.GetFilter()!, StringComparison.Ordinal);
    }

    private static async Task AssertUniqueFailureAsync(ValueTask<Guid> pending)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => pending.AsTask()).ConfigureAwait(true);
        var provider = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(2067, provider.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
        Assert.Contains("Brands.Slug", provider.Message, StringComparison.Ordinal);
        Assert.Contains("Brands.TenantId", provider.Message, StringComparison.Ordinal);
    }

    private static async Task<Guid> CreateAsync(Store store, string tenant, CreateBrandCommand command)
    {
        using var db = store.Open(tenant);
        return await new CreateBrandCommandHandler(db).Handle(command, TestToken).ConfigureAwait(true);
    }

    private static async Task AssertTenantAsync(Store store, string tenant, Guid id, string? description)
    {
        using var db = store.Open(tenant);
        var row = await db.Brands.SingleAsync(TestToken).ConfigureAwait(true);
        Assert.Equal(id, row.Id);
        Assert.Equal(tenant, db.Entry(row).Property<string>("TenantId").CurrentValue);
        Assert.Equal(description, row.Description);
        Assert.False(row.IsDeleted);
    }

    private static async Task AssertEmptyAsync(Store store)
    {
        using var verify = store.Open();
        Assert.False(await verify.Brands.AnyAsync(TestToken).ConfigureAwait(true));
    }

    private static CatalogDbContext Context(string? tenantId, DbContextOptions<CatalogDbContext> options)
    {
        var context = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
        AppTenantInfo? tenant = tenantId is null ? null : new AppTenantInfo(tenantId, tenantId, tenantId);
        context.TenantInfo.Returns(tenant);
        ((IMultiTenantContext)context).TenantInfo.Returns(tenant);

        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(context);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        return new CatalogDbContext(accessor, options, Options.Create(new DatabaseOptions()), environment);
    }

    private sealed class Store : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");

        public static async Task<Store> StartAsync()
        {
            var store = new Store();
            try
            {
                await store.connection.OpenAsync(TestToken).ConfigureAwait(true);
                using var db = store.Open();
                await db.Database.EnsureCreatedAsync(TestToken).ConfigureAwait(true);
                return store;
            }
            catch
            {
                store.Dispose();
                throw;
            }
        }

        public CatalogDbContext Open(string? tenant = First, Probe? probe = null)
        {
            var builder = new DbContextOptionsBuilder<CatalogDbContext>().UseSqlite(connection);
            if (probe is not null)
            {
                builder.AddInterceptors(probe, probe.Read, NoBrandMaterialization.Instance);
            }

            return Context(tenant, builder.Options);
        }

        public void Dispose() => connection.Dispose();
    }

    private sealed class Probe : SaveChangesInterceptor
    {
        public Reads Read { get; } = new();
        public List<CancellationToken> Saves { get; } = [];
        public int Completions { get; private set; }
        public Func<CancellationToken, Task>? BeforeSave { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves.Add(cancellationToken);
            if (BeforeSave is not null)
            {
                await BeforeSave(cancellationToken).ConfigureAwait(true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Completions++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class NoBrandMaterialization : IMaterializationInterceptor
    {
        public static NoBrandMaterialization Instance { get; } = new();

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            Assert.IsNotType<Brand>(entity);
            return entity;
        }
    }

    private sealed class Reads : DbCommandInterceptor
    {
        public Action? BeforeRead { get; set; }
        public List<string> Queries { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.CommandSource == CommandSource.LinqQuery)
            {
                Queries.Add(command.CommandText);
                Tokens.Add(cancellationToken);
                BeforeRead?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return ValueTask.FromResult(result);
        }
    }
}
