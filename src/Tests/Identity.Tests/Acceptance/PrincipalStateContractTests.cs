using System.Data;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Events;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class PrincipalStateContractTests
{
    [Fact]
    public void Construction_checks_dependencies_before_lazy_database_configuration()
    {
        var tenant = new AppTenantInfo("home", "home") { ConnectionString = "Host=localhost;Database=home" };
        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant);
        var options = new DbContextOptionsBuilder<IdentityDbContext>().Options;
        var settings = Options.Create(new DatabaseOptions { Provider = "unavailable" });
        var environment = Substitute.For<IHostEnvironment>();
        Assert.Throws<ArgumentNullException>("multiTenantContextAccessor",
            () => new IdentityDbContext(null!, options, settings, environment));
        Assert.Throws<ArgumentNullException>("settings",
            () => new IdentityDbContext(accessor, options, null!, environment));
        Assert.Throws<ArgumentNullException>("environment",
            () => new IdentityDbContext(accessor, options, settings, null!));

        using var db = new IdentityDbContext(accessor, options, settings, environment);
        Assert.Same(tenant, db.TenantInfo);
        var error = Assert.Throws<InvalidOperationException>(() => db.Model);
        Assert.Equal("Unsupported database provider.", error.Message);
    }

    [Theory]
    [InlineData("Host=localhost;Database=home", "home", true)]
    [InlineData("Host=localhost;Database=home", "home", false)]
    [InlineData("  \t", "shared", false)]
    public void Deferred_routing_uses_the_original_tenant_and_environment(
        string connection, string expectedDatabase, bool development)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMultiTenant<AppTenantInfo>();
        using var provider = services.BuildServiceProvider();
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var home = new AppTenantInfo("home", "home") { ConnectionString = connection };
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(home);
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(development ? Environments.Development : Environments.Production);
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=shared", setup => setup.MigrationsAssembly("Shared.Migrations")).Options;
        var settings = Options.Create(new DatabaseOptions
        {
            Provider = "PostgreSQL",
            MigrationsAssembly = "Home.Migrations",
            ConnectionString = "Host=localhost;Database=unrelated"
        });
        using var db = new IdentityDbContext(accessor, options, settings, environment);
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(
            new AppTenantInfo("next", "next") { ConnectionString = "Host=localhost;Database=next" });
        environment.EnvironmentName.Returns(development ? Environments.Production : Environments.Development);

        var selected = db.Database.GetDbConnection();
        Assert.Same(home, db.TenantInfo);
        Assert.Equal(expectedDatabase, selected.Database);
        Assert.Equal(ConnectionState.Closed, selected.State);
        var effective = db.GetService<IDbContextOptions>();
        Assert.Equal(expectedDatabase == "home" ? "Home.Migrations" : "Shared.Migrations",
            RelationalOptionsExtension.Extract(effective).MigrationsAssembly);
        var core = effective.FindExtension<CoreOptionsExtension>();
        Assert.NotNull(core);
        Assert.Equal(development, core.IsSensitiveDataLoggingEnabled);
        Assert.Equal(development, core.DetailedErrorsEnabled);
    }

    [Fact]
    public void PostgreSql_model_preserves_identity_sets_membership_and_global_grants()
    {
        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(new("acme", "acme"));
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql().Options;
        using var db = new IdentityDbContext(accessor, options, Options.Create(new DatabaseOptions()),
            Substitute.For<IHostEnvironment>());
        Assert.Same(db.Set<Group>(), db.Groups);
        Assert.Same(db.Set<GroupRole>(), db.GroupRoles);
        Assert.Same(db.Set<UserGroup>(), db.UserGroups);
        Assert.Same(db.Set<UserSession>(), db.UserSessions);
        Assert.Same(db.Set<PasswordHistory>(), db.PasswordHistories);
        Assert.Same(db.Set<ImpersonationGrant>(), db.ImpersonationGrants);

        var model = db.GetService<IDesignTimeModel>().Model;
        var groups = ScopedTable<Group>(model, "Groups", "Id");
        var table = StoreObjectIdentifier.Table("Groups", "identity");
        Assert.False(groups.FindProperty("Name")!.IsNullable);
        Assert.Equal(256, groups.FindProperty("Name")!.GetMaxLength());
        Assert.Equal(1024, groups.FindProperty("Description")!.GetMaxLength());
        Assert.Equal("CreatedAt", groups.FindProperty("CreatedOnUtc")!.GetColumnName(table));
        Assert.Equal("CURRENT_TIMESTAMP", groups.FindProperty("CreatedOnUtc")!.GetDefaultValueSql());
        Assert.Equal("ModifiedAt", groups.FindProperty("LastModifiedOnUtc")!.GetColumnName(table));
        Assert.Equal("ModifiedBy", groups.FindProperty("LastModifiedBy")!.GetColumnName(table));
        Assert.Equal(new[] { "IsDefault", "IsDeleted", "Name" },
            groups.GetIndexes().Select(i => Assert.Single(i.Properties).Name).Order(StringComparer.Ordinal));
        foreach (var navigation in new[] { "GroupRoles", "UserGroups" })
        {
            var link = groups.FindNavigation(navigation);
            Assert.NotNull(link);
            Assert.True(link.IsCollection);
            Assert.Equal(DeleteBehavior.Cascade, link.ForeignKey.DeleteBehavior);
            Assert.Equal("GroupId", Assert.Single(link.ForeignKey.Properties).Name);
        }

        ScopedTable<GroupRole>(model, "GroupRoles", "GroupId", "RoleId");
        ScopedTable<UserGroup>(model, "UserGroups", "UserId", "GroupId");
        ScopedTable<PasswordHistory>(model, "PasswordHistory", "Id");
        ScopedTable<UserSession>(model, "UserSessions", "Id");
        ScopedTable<IdentityUserLogin<string>>(model, "UserLogins", "LoginProvider", "ProviderKey");
        ScopedTable<IdentityUserClaim<string>>(model, "UserClaims", "Id");
        ScopedTable<IdentityUserToken<string>>(model, "UserTokens", "UserId", "LoginProvider", "Name");
        ScopedTable<IdentityUserRole<string>>(model, "UserRoles", "UserId", "RoleId");
        var role = ScopedTable<GhaylRole>(model, "Roles", "Id");
        var user = ScopedTable<GhaylUser>(model, "Users", "Id");
        Assert.Equal(new[] { "NormalizedName", "TenantId" },
            Assert.Single(role.GetIndexes(), item => item.IsUnique).Properties.Select(p => p.Name));
        Assert.Equal(new[] { "NormalizedUserName", "TenantId" },
            Assert.Single(user.GetIndexes(), item => item.IsUnique).Properties.Select(p => p.Name));
        var grants = model.FindEntityType(typeof(ImpersonationGrant));
        Assert.NotNull(grants);
        Assert.Equal("identity", grants.GetSchema());
        Assert.Equal("ImpersonationGrants", grants.GetTableName());
        Assert.Null(grants.FindProperty("TenantId"));
        Assert.Empty(grants.GetDeclaredQueryFilters());
        Assert.Equal("Jti", Assert.Single(Assert.Single(grants.GetIndexes(), i => i.IsUnique).Properties).Name);
    }

    private static IEntityType ScopedTable<T>(IModel model, string table, params string[] key)
    {
        var entity = model.FindEntityType(typeof(T));
        Assert.NotNull(entity);
        Assert.Equal("identity", entity.GetSchema());
        Assert.Equal(table, entity.GetTableName());
        Assert.Equal(key, entity.FindPrimaryKey()!.Properties.Select(property => property.Name));
        var tenant = entity.FindProperty("TenantId");
        Assert.NotNull(tenant);
        Assert.False(tenant.IsNullable);
        Assert.Equal(typeof(string), tenant.ClrType);
        Assert.NotEmpty(entity.GetDeclaredQueryFilters());
        return entity;
    }

    [Fact]
    public async Task Shared_store_scopes_groups_even_after_soft_deletion_and_keeps_grants_global()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var store = new IdentityAcceptanceStore();
        await store.InitializeAsync();
        var retired = Group.Create("Review", isDefault: true, isSystemGroup: true);
        retired.Delete("operator");
        var now = DateTime.UtcNow;
        var grant = ImpersonationGrant.Create(Guid.NewGuid(), "synthetic-grant", "actor", null,
            "acme", "subject", null, "other", "synthetic check", now, now.AddMinutes(5));
        await using (var writer = store.Open())
        {
            writer.Groups.Add(retired);
            writer.ImpersonationGrants.Add(grant);
            await writer.SaveChangesAsync(ct);
        }
        await using (var other = store.Open("other"))
        {
            Assert.Empty(await other.Groups.ToListAsync(ct));
            Assert.Equal(grant.Id, (await other.ImpersonationGrants.SingleAsync(ct)).Id);
            other.Groups.Add(Group.Create("Review"));
            await other.SaveChangesAsync(ct);
        }
        await using var reader = store.Open();
        var reloaded = await reader.Groups.SingleAsync(ct);
        Assert.Equal(retired.Id, reloaded.Id);
        Assert.True(reloaded.IsDeleted);
        Assert.True(reloaded.IsDefault);
        Assert.True(reloaded.IsSystemGroup);
        Assert.Equal("operator", reloaded.DeletedBy);
    }

    [Fact]
    public void Group_preserves_raw_values_links_and_independent_audit_stamps()
    {
        var start = TimeProvider.System.GetUtcNow();
        var group = Group.Create("  مراجعة  ", "  description  ", true, true, "founder");
        var other = Group.Create("  مراجعة  ");
        Assert.NotEqual(Guid.Empty, group.Id);
        Assert.NotEqual(other.Id, group.Id);
        Assert.Equal("  مراجعة  ", group.Name);
        Assert.Equal("  description  ", group.Description);
        Assert.InRange(group.CreatedOnUtc, start, TimeProvider.System.GetUtcNow());
        Assert.Equal(TimeSpan.Zero, group.CreatedOnUtc.Offset);
        Assert.Null(group.LastModifiedOnUtc);
        Assert.Null(group.DeletedOnUtc);
        Assert.False(other.IsDeleted);
        Assert.False(other.IsDefault);
        Assert.False(other.IsSystemGroup);
        Assert.Empty(group.UserGroups);
        Assert.Empty(group.GroupRoles);
        var role = GroupRole.Create(group.Id, "role");
        var member = UserGroup.Create("user", group.Id);
        group.GroupRoles.Add(role);
        group.UserGroups.Add(member);

        group.Update("   ", null, "editor");
        Assert.Equal("   ", group.Name);
        Assert.Null(group.Description);
        Assert.Equal("editor", group.LastModifiedBy);
        Assert.InRange(group.LastModifiedOnUtc!.Value, start, TimeProvider.System.GetUtcNow());
        Assert.True(group.IsDefault);
        group.SetAsDefault(true);
        Assert.Null(group.LastModifiedBy);
        group.SetAsDefault(false, "manager");
        var modified = group.LastModifiedOnUtc;
        Assert.InRange(modified!.Value, start, TimeProvider.System.GetUtcNow());
        group.Delete("first");
        Assert.Equal("first", group.DeletedBy);
        group.Delete();
        Assert.True(group.IsDeleted);
        Assert.Null(group.DeletedBy);
        Assert.InRange(group.DeletedOnUtc!.Value, start, TimeProvider.System.GetUtcNow());
        Assert.Equal(modified, group.LastModifiedOnUtc);
        Assert.Equal("manager", group.LastModifiedBy);
        Assert.Equal("founder", group.CreatedBy);
        Assert.True(group.IsSystemGroup);
        Assert.False(group.IsDefault);
        Assert.Same(role, Assert.Single(group.GroupRoles));
        Assert.Same(member, Assert.Single(group.UserGroups));
        Assert.Empty(other.GroupRoles);
        Assert.Empty(other.UserGroups);
        var deleted = group.DeletedOnUtc;
        group.Update("Archived", null);
        Assert.Null(group.LastModifiedBy);
        Assert.Equal("Archived", group.Name);
        Assert.True(group.IsDeleted);
        Assert.Equal(deleted, group.DeletedOnUtc);
    }

    [Fact]
    public async Task Missing_event_faults_the_task_while_blank_recipients_do_nothing()
    {
        var mail = Substitute.For<IMailService>();
        var log = Substitute.For<ILogger<UserRegisteredEmailHandler>>();
        var handler = new UserRegisteredEmailHandler(mail, log);
        var ct = new CancellationToken(canceled: true);
        var missing = handler.HandleAsync(null!, ct);
        var error = await Assert.ThrowsAsync<ArgumentNullException>(async () => await missing);
        Assert.Equal("event", error.ParamName);
        await handler.HandleAsync(Registration() with { Email = null! }, ct);
        await handler.HandleAsync(Registration() with { Email = "  \u2003\t" }, ct);
        Assert.Empty(mail.ReceivedCalls());
        Assert.Empty(log.ReceivedCalls());
    }

    [Fact]
    public async Task Welcome_waits_for_one_delivery_and_preserves_the_recipient_and_plain_text()
    {
        var ct = TestContext.Current.CancellationToken;
        var delivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mail = Substitute.For<IMailService>();
        mail.SendAsync(Arg.Any<MailRequest>(), ct).Returns(delivery.Task);
        var log = Substitute.For<ILogger<UserRegisteredEmailHandler>>();
        var handler = new UserRegisteredEmailHandler(mail, log);
        var registration = Registration() with { FirstName = "A & <B>", Email = " visitor@example.test " };
        var pending = handler.HandleAsync(registration, ct);
        Assert.False(pending.IsCompleted);
        delivery.SetResult();
        await pending;

        var args = Assert.Single(mail.ReceivedCalls()).GetArguments();
        Assert.Equal(ct, Assert.IsType<CancellationToken>(args[1]));
        var request = Assert.IsType<MailRequest>(args[0]);
        Assert.Equal(registration.Email, Assert.Single(request.To));
        Assert.Equal("Welcome!", request.Subject);
        Assert.Equal("Hi A & <B>, thanks for registering.", request.TextBody);
        Assert.Equal("<p>Hi A &amp; &lt;B&gt;, thanks for registering.</p>", request.Body);
        Assert.Empty(request.Cc);
        Assert.Empty(request.Bcc);
        Assert.Empty(request.Headers);
        Assert.Empty(request.AttachmentData);
        Assert.Empty(log.ReceivedCalls());
    }

    [Theory]
    [InlineData("synchronous")]
    [InlineData("faulted")]
    [InlineData("canceled")]
    public async Task Welcome_counts_cancellation_as_a_single_sanitized_warning(string outcome)
    {
        var ct = outcome == "canceled" ? new CancellationToken(canceled: true) : TestContext.Current.CancellationToken;
        var registration = Registration();
        var failure = new IOException($"Delivery refused for {registration.Email}.");
        var mail = Substitute.For<IMailService>();
        mail.SendAsync(Arg.Any<MailRequest>(), ct).Returns(_ => outcome switch
        {
            "synchronous" => throw failure,
            "canceled" => Task.FromCanceled(ct),
            _ => Task.FromException(failure)
        });
        var log = Substitute.For<ILogger<UserRegisteredEmailHandler>>();
        log.IsEnabled(LogLevel.Warning).Returns(true);
        var handler = new UserRegisteredEmailHandler(mail, log);
        await handler.HandleAsync(registration, ct);

        var send = Assert.Single(mail.ReceivedCalls());
        Assert.Equal(ct, Assert.IsType<CancellationToken>(send.GetArguments()[1]));
        var args = Assert.Single(log.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .GetArguments();
        Assert.Equal(LogLevel.Warning, Assert.IsType<LogLevel>(args[0]));
        var id = Assert.IsType<EventId>(args[1]);
        Assert.Equal(6109, id.Id);
        Assert.Equal("WelcomeEmailFailed", id.Name);
        Assert.Null(args[3]);
        var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(args[2]);
        var template = Assert.Single(fields);
        Assert.Equal("{OriginalFormat}", template.Key);
        Assert.Equal("Welcome email delivery failed.", template.Value);
    }

    private static UserRegisteredIntegrationEvent Registration() =>
        new(Guid.NewGuid(), DateTime.UtcNow, "home", "request", "test", "visitor",
            "visitor@example.test", "Visitor", "Example");
}
