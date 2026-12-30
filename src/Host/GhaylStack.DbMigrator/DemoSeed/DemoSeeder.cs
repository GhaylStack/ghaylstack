using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Catalog.Contracts.Authorization;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Provisioning;
using GhaylStack.Modules.Tickets.Contracts.Authorization;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RootTenant = GhaylStack.Framework.Shared.Multitenancy.MultitenancyConstants.Root;

namespace GhaylStack.DbMigrator.DemoSeed;

internal sealed class DemoSeeder(IServiceProvider services, IConfiguration config, ILogger<DemoSeeder> logger)
{
    private sealed record DemoTenant(string Id, string Name, string AdminEmail, string Issuer, string PlanKey);
    private sealed record DemoUser(string UserName, string Email, string FirstName, string LastName, IReadOnlyList<string> Roles);
    private sealed record DemoRole(string Name, string Description, IReadOnlyList<string> Permissions);

    private static readonly DemoTenant Acme = new("acme", "Acme Corp", "admin@acme.com", "ghayl.demo.acme", "pro-annual");
    private static readonly DemoTenant Globex = new("globex", "Globex", "admin@globex.com", "ghayl.demo.globex", "free");

    private static readonly DemoRole[] AcmeRoles =
    [
        new("Manager", "Catalog and request coordinator / منسق المنتجات والطلبات",
        [
            CatalogPermissions.Brands.View, CatalogPermissions.Categories.View,
            CatalogPermissions.Products.View, CatalogPermissions.Products.Update,
            CatalogPermissions.Products.AdjustStock, TicketsPermissions.Tickets.View,
            TicketsPermissions.Tickets.Assign, TicketsPermissions.Tickets.Comment,
            ChatPermissions.Channels.View, ChatPermissions.Messages.Send
        ]),
        new("Support", "Service desk team / فريق الدعم",
        [
            TicketsPermissions.Tickets.View, TicketsPermissions.Tickets.Respond,
            TicketsPermissions.Tickets.Comment, TicketsPermissions.Tickets.Resolve,
            ChatPermissions.Channels.View, ChatPermissions.Messages.Send
        ])
    ];

    private static readonly DemoUser[] AcmeUsers =
    [
        Member("acme", "manager", "Maya", "Lin", "Manager"),
        Member("acme", "support", "Sam", "Rivera", "Support"),
        Member("acme", "alice", "Alice", "Nguyen"),
        Member("acme", "bob", "Bob", "Patel"),
        Member("acme", "carol", "Carol", "Smith"),
        Member("acme", "dan", "Dan", "Mueller"),
        Member("acme", "erin", "Erin", "Okafor"),
        Member("acme", "frank", "Frank", "Tanaka"),
        Member("acme", "gina", "Gina", "Kowalski"),
        Member("acme", "henry", "Henry", "Park")
    ];

    private static readonly DemoUser GlobexMember = Member("globex", "dave", "Dave", "Hartwell");
    private static readonly DemoUser RootMember = new(
        "root.superadmin", "superadmin@root.com", "Super", "Admin", [RoleConstants.Admin]);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireDevelopment(services.GetRequiredService<IHostEnvironment>(), config);
        string password = config["Seed:DemoPassword"]!;
        var catalog = services.GetRequiredService<TenantDbContext>();
        var tenants = await catalog.TenantInfo.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        VerifyInstallation(tenants);
        var root = tenants.SingleOrDefault(item => item.Id == RootTenant.Id) ?? throw WrongInstallation();
        if (Same(root.AdminEmail, RootMember.Email))
        {
            throw WrongInstallation();
        }

        foreach (var profile in new[] { Acme, Globex })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tenant = tenants.SingleOrDefault(item => item.Id == profile.Id)
                ?? await CreateTenantAsync(catalog, profile, cancellationToken).ConfigureAwait(false);
            await InitializeAsync(tenant, password, cancellationToken).ConfigureAwait(false);
            await PopulateAsync(tenant, profile, password, cancellationToken).ConfigureAwait(false);
            await CompleteHistoryAsync(catalog, tenant.Id, cancellationToken).ConfigureAwait(false);
        }

        await PopulateAsync(root, null, password, cancellationToken).ConfigureAwait(false);
        MigratorText.Report(logger, "Development fixtures prepared.", "تم تجهيز البيانات التجريبية.");
    }

    internal static void RequireDevelopment(IHostEnvironment environment, IConfiguration configuration)
    {
        if (!environment.IsDevelopment() ||
            ConflictingEnvironment(configuration["DOTNET_ENVIRONMENT"]) ||
            ConflictingEnvironment(configuration["ASPNETCORE_ENVIRONMENT"]))
        {
            throw new MigrationRefusedException(
                "Demo seeding requires an isolated Development installation.",
                "تتطلب البيانات التجريبية بيئة تطوير معزولة.");
        }

        if (string.IsNullOrWhiteSpace(configuration["Seed:DemoPassword"]))
        {
            throw new MigrationRefusedException(
                "Set Seed:DemoPassword before seeding the demo.",
                "حدّد Seed:DemoPassword قبل تهيئة البيانات التجريبية.");
        }
    }

    internal static void VerifyInstallation(IReadOnlyList<AppTenantInfo> tenants)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tenant in tenants)
        {
            if (!ids.Add(tenant.Id) || tenant.Identifier != tenant.Id ||
                !string.IsNullOrWhiteSpace(tenant.ConnectionString) || !tenant.IsActive)
            {
                throw WrongInstallation();
            }

            bool recognized = tenant.Id == RootTenant.Id
                ? tenant.Name == RootTenant.Name && Same(tenant.AdminEmail, RootTenant.EmailAddress)
                : Recognizes(tenant, Acme) || Recognizes(tenant, Globex);
            if (!recognized)
            {
                throw WrongInstallation();
            }
        }
    }

    // Issuer belongs to the stored tenant. Matching must neither rewrite it nor rely on an issuer alias.
    private static bool Recognizes(AppTenantInfo tenant, DemoTenant profile) =>
        tenant.Id == profile.Id && tenant.Name == profile.Name && Same(tenant.AdminEmail, profile.AdminEmail);

    private static bool ConflictingEnvironment(string? value) =>
        !string.IsNullOrEmpty(value) && !Same(value, Environments.Development);

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static MigrationRefusedException WrongInstallation() => new(
        "The installation or an account does not match the isolated demo.",
        "لا تتطابق البيئة أو أحد الحسابات مع البيانات التجريبية المعزولة.");

    private static DemoUser Member(string tenant, string handle, string first, string last, string? role = null) =>
        new($"{tenant}.{handle}", $"{handle}@{tenant}.com", first, last,
            role is null ? [RoleConstants.Basic] : [RoleConstants.Basic, role]);

    private static async Task<AppTenantInfo> CreateTenantAsync(
        TenantDbContext catalog, DemoTenant profile, CancellationToken cancellationToken)
    {
        var tenant = new AppTenantInfo(profile.Id, profile.Name, null, profile.AdminEmail, profile.Issuer)
        {
            Plan = profile.PlanKey
        };
        tenant.Activate();
        tenant.SetValidity(DateTime.UtcNow.AddYears(1));
        catalog.TenantInfo.Add(tenant);
        await catalog.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return tenant;
    }

    private async Task InitializeAsync(AppTenantInfo tenant, string password, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var operations = scope.ServiceProvider.GetRequiredService<ITenantService>();
        await operations.MigrateTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var initial = scope.ServiceProvider.GetService<ITenantInitialPasswordBuffer>();
        initial?.Store(tenant.Id, password);
        try
        {
            await operations.SeedTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            initial?.TryConsume(tenant.Id);
        }
    }

    private async Task PopulateAsync(
        AppTenantInfo tenant, DemoTenant? profile, string password, CancellationToken cancellationToken)
    {
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        try
        {
            await using var scope = services.CreateAsyncScope();
            var local = scope.ServiceProvider;
            CheckScope(local.GetRequiredService<IdentityDbContext>(), tenant.Id);
            var users = local.GetRequiredService<UserManager<GhaylUser>>();
            var roles = local.GetRequiredService<RoleManager<GhaylRole>>();
            if (profile is null)
            {
                await EnsureUserAsync(users, roles, RootMember, password, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (profile == Acme)
            {
                foreach (var role in AcmeRoles)
                {
                    await EnsureRoleAsync(roles, role, cancellationToken).ConfigureAwait(false);
                }
            }

            var members = await LocalMembersAsync(users, roles, profile, password, cancellationToken).ConfigureAwait(false);
            await SubscribeAsync(local.GetRequiredService<BillingDbContext>(), profile, cancellationToken).ConfigureAwait(false);
            string currency = local.GetRequiredService<IOptions<BillingCurrencyOptions>>().Value.DefaultCurrency;
            await CatalogAsync(local.GetRequiredService<CatalogDbContext>(), profile.Id, currency, cancellationToken).ConfigureAwait(false);
            await TicketsAsync(local.GetRequiredService<TicketsDbContext>(), profile, members, cancellationToken).ConfigureAwait(false);
            await ChatAsync(local.GetRequiredService<ChatDbContext>(), profile, members, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static void CheckScope(IMultiTenantDbContext context, string expected)
    {
        if (context.TenantInfo?.Id != expected)
        {
            throw WrongInstallation();
        }
    }

    private static async Task CompleteHistoryAsync(
        TenantDbContext catalog, string tenantId, CancellationToken cancellationToken)
    {
        if (await catalog.TenantProvisionings.AnyAsync(item => item.TenantId == tenantId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var history = new TenantProvisioning(tenantId, Guid.NewGuid().ToString("N"));
        history.MarkRunning(TenantProvisioningStepName.Database.ToString());
        foreach (var name in Enum.GetValues<TenantProvisioningStepName>())
        {
            var step = new TenantProvisioningStep(history.Id, name);
            step.MarkRunning();
            step.MarkCompleted();
            history.Steps.Add(step);
        }

        history.MarkCompleted();
        catalog.TenantProvisionings.Add(history);
        await catalog.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, string>> LocalMembersAsync(
        UserManager<GhaylUser> users, RoleManager<GhaylRole> roles, DemoTenant profile,
        string password, CancellationToken cancellationToken)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        var admin = await users.FindByEmailAsync(profile.AdminEmail).ConfigureAwait(false);
        if (admin is not null)
        {
            if (!admin.IsActive || !Same(admin.Email, profile.AdminEmail) ||
                !await users.IsInRoleAsync(admin, RoleConstants.Admin).ConfigureAwait(false))
            {
                throw WrongInstallation();
            }

            await MatchPasswordAsync(users, admin, password, cancellationToken).ConfigureAwait(false);
            members.Add("admin", admin.Id);
        }

        DemoUser[] accounts = profile == Acme ? AcmeUsers : [GlobexMember];
        foreach (var account in accounts)
        {
            var user = await EnsureUserAsync(users, roles, account, password, cancellationToken).ConfigureAwait(false);
            string handle = account.UserName[(profile.Id.Length + 1)..];
            members.Add(handle, user.Id);
        }

        return members;
    }

    private static async Task EnsureRoleAsync(
        RoleManager<GhaylRole> roles, DemoRole profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var role = await roles.FindByNameAsync(profile.Name).ConfigureAwait(false);
        if (role is null)
        {
            role = new GhaylRole(profile.Name, profile.Description);
            Succeeded(await roles.CreateAsync(role).ConfigureAwait(false));
        }

        var existing = await roles.GetClaimsAsync(role).ConfigureAwait(false);
        foreach (string permission in profile.Permissions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!existing.Any(claim => claim.Type == ClaimConstants.Permission && claim.Value == permission))
            {
                Succeeded(await roles.AddClaimAsync(role, new Claim(ClaimConstants.Permission, permission)).ConfigureAwait(false));
            }
        }
    }

    private static async Task<GhaylUser> EnsureUserAsync(
        UserManager<GhaylUser> users, RoleManager<GhaylRole> roles, DemoUser profile,
        string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await users.FindByEmailAsync(profile.Email).ConfigureAwait(false);
        if (user is null)
        {
            if (await users.FindByNameAsync(profile.UserName).ConfigureAwait(false) is not null)
            {
                throw WrongInstallation();
            }

            user = new GhaylUser
            {
                UserName = profile.UserName,
                Email = profile.Email,
                FirstName = profile.FirstName,
                LastName = profile.LastName,
                IsActive = true,
                EmailConfirmed = true
            };
            Succeeded(await users.CreateAsync(user, password).ConfigureAwait(false));
        }
        else
        {
            if (!user.IsActive || !Same(user.Email, profile.Email) || !Same(user.UserName, profile.UserName) ||
                user.FirstName != profile.FirstName || user.LastName != profile.LastName)
            {
                throw WrongInstallation();
            }

            await MatchPasswordAsync(users, user, password, cancellationToken).ConfigureAwait(false);
        }

        foreach (string role in profile.Roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await roles.RoleExistsAsync(role).ConfigureAwait(false) &&
                !await users.IsInRoleAsync(user, role).ConfigureAwait(false))
            {
                Succeeded(await users.AddToRoleAsync(user, role).ConfigureAwait(false));
            }
        }

        return user;
    }

    private static async Task MatchPasswordAsync(
        UserManager<GhaylUser> users, GhaylUser user, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await users.CheckPasswordAsync(user, password).ConfigureAwait(false))
        {
            string reset = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Succeeded(await users.ResetPasswordAsync(user, reset, password).ConfigureAwait(false));
        }
    }

    private static void Succeeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new MigrationRefusedException(
                "A demo identity update failed. Check the configured password policy and account ownership.",
                "تعذّر تحديث حساب تجريبي. تحقّق من سياسة كلمة المرور وملكية الحساب.");
        }
    }

    private static async Task SubscribeAsync(BillingDbContext billing, DemoTenant profile, CancellationToken cancellationToken)
    {
        var plan = await billing.Plans.AsNoTracking().SingleOrDefaultAsync(
            item => item.Key == profile.PlanKey && item.IsActive, cancellationToken).ConfigureAwait(false);
        if (plan is null)
        {
            return;
        }

        var subscription = await billing.Subscriptions.SingleOrDefaultAsync(
            item => item.TenantId == profile.Id && item.Status == SubscriptionStatus.Active,
            cancellationToken).ConfigureAwait(false);
        if (subscription is null)
        {
            DateTime start = DateTime.UtcNow;
            subscription = Subscription.Create(profile.Id, plan.Id, start, start.AddMonths(plan.TermMonths));
            billing.Subscriptions.Add(subscription);
        }

        if (subscription.PlanId == plan.Id && plan.TermPrice.Amount > 0)
        {
            await EnsureInvoiceAsync(billing, subscription, plan, cancellationToken).ConfigureAwait(false);
        }

        await billing.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureInvoiceAsync(
        BillingDbContext billing, Subscription subscription, BillingPlan plan, CancellationToken cancellationToken)
    {
        DateTime start = subscription.StartUtc;
        string number = string.Create(CultureInfo.InvariantCulture, $"SUB-{start:yyyyMM}-{subscription.TenantId.ToUpperInvariant()}");
        if (await billing.Invoices.AnyAsync(
            item => item.TenantId == subscription.TenantId && item.InvoiceNumber == number, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var invoice = Invoice.CreateDraft(subscription.TenantId, number, start.Year, start.Month,
            plan.Currency, InvoicePurpose.Subscription, start, subscription.EndUtc ?? start.AddMonths(plan.TermMonths));
        invoice.AddLineItem(InvoiceLineItemKind.BaseFee, plan.Name, 1m, plan.TermPrice.Amount);
        invoice.Issue();
        billing.Invoices.Add(invoice);
    }

    private static async Task CatalogAsync(
        CatalogDbContext catalog, string tenantId, string currency, CancellationToken cancellationToken)
    {
        CheckScope(catalog, tenantId);
        if (await catalog.Brands.AnyAsync(cancellationToken).ConfigureAwait(false) ||
            await catalog.Categories.AnyAsync(cancellationToken).ConfigureAwait(false) ||
            await catalog.Products.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var brand = Brand.Create("Fieldnote", "Field supplies / لوازم ميدانية", null);
        var paper = Category.Create("Stationery", "Paper goods / قرطاسية", null);
        var bags = Category.Create("Organizers", "Storage and carrying / حفظ ونقل", null);
        catalog.Brands.Add(brand);
        catalog.Categories.AddRange(paper, bags);
        catalog.Products.AddRange(
            Product.Create("FIELD-N01", "Trail journal", "دفتر الرحلات", brand.Id, paper.Id, new Money(4.50m, currency), 48),
            Product.Create("FIELD-N02", "Index cards", "بطاقات الفهرسة", brand.Id, paper.Id, new Money(1.25m, currency), 130),
            Product.Create("FIELD-B01", "Canvas case", "حافظة قماشية", brand.Id, bags.Id, new Money(8m, currency), 17));
        await catalog.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task TicketsAsync(
        TicketsDbContext db, DemoTenant profile, Dictionary<string, string> members, CancellationToken cancellationToken)
    {
        CheckScope(db, profile.Id);
        if (await db.Tickets.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (profile == Acme)
        {
            AddTicket(db, members, "A-001", "alice", "support", TicketPriority.High,
                "Barcode labels shifted / انزياح ملصقات الباركود", "The left edge is clipped.", "I adjusted the paper guide.", true);
            AddTicket(db, members, "A-002", "bob", "support", TicketPriority.Medium,
                "Reserve two cases / حجز حافظتين", "Please hold them for the workshop.", "I will check shelf four.", false);
            AddTicket(db, members, "A-003", "carol", "manager", TicketPriority.Low,
                "Update pickup hours / تعديل مواعيد الاستلام", "Saturday hours have changed.", "The new hours are posted.", true);
            AddTicket(db, members, "A-004", "dan", "support", TicketPriority.High,
                "Damaged paper carton / تلف صندوق الورق", "The corner is damp.", "We have set it aside for inspection.", false);
            AddTicket(db, members, "A-005", "erin", "manager", TicketPriority.Medium,
                "Recount aisle three / جرد الممر الثالث", "The count differs by one.", "The last unit was on display.", true);
            AddTicket(db, members, "A-006", "gina", "support", TicketPriority.Low,
                "Add a shelf divider / إضافة فاصل للرف", "Two sizes are mixed.", "I ordered a narrow divider.", false);
        }
        else
        {
            AddTicket(db, members, "G-001", "dave", "admin", TicketPriority.Medium,
                "Replace the sign / استبدال اللافتة", "The print has faded.", "A replacement is installed.", true);
            AddTicket(db, members, "G-002", "admin", "dave", TicketPriority.Low,
                "Check delivery window / مراجعة موعد التسليم", "Please confirm Thursday.", "I requested the morning slot.", false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AddTicket(
        TicketsDbContext db, Dictionary<string, string> members, string number, string reporter, string author,
        TicketPriority priority, string title, string description, string comment, bool resolved)
    {
        if (!Guid.TryParse(members.GetValueOrDefault(reporter), out var submitter))
        {
            return;
        }

        bool assigned = Guid.TryParse(members.GetValueOrDefault(author), out var responder);
        var ticket = Ticket.Create(number, title, description, priority, submitter, assigned ? responder : null);
        if (assigned)
        {
            ticket.AddComment(responder, comment);
            if (resolved)
            {
                ticket.Resolve(comment);
            }
        }

        db.Tickets.Add(ticket);
    }

    private static async Task ChatAsync(
        ChatDbContext db, DemoTenant profile, Dictionary<string, string> members, CancellationToken cancellationToken)
    {
        CheckScope(db, profile.Id);
        if (await db.Channels.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (profile == Acme)
        {
            Room(db, members, "packing-desk", false, ["manager", "alice", "bob", "carol", "support"],
                [("alice", "The label roll is ready."), ("bob", "I will print the first batch."),
                 ("carol", "سأراجع الكميات قبل الإرسال."), ("manager", "Please keep one sample for the desk.")]);
            Room(db, members, "field-notes", false, ["erin", "frank", "gina", "henry"],
                [("erin", "Which case fits the new cards?"), ("frank", "The canvas one leaves room for a pencil."),
                 ("henry", "سأضع نموذجاً قرب المدخل.")]);
            Room(db, members, "shift-leads", true, ["manager", "support"],
                [("support", "Two requests need a second look."), ("manager", "Let's review them after the count.")]);
            if (members.TryGetValue("alice", out var first) && members.TryGetValue("dan", out var second) && first != second)
            {
                var direct = ChatChannel.CreateDirect(first, second);
                db.Channels.Add(direct);
                Post(db, direct, first, "Did the spare guides arrive?");
                Post(db, direct, second, "نعم، وضعتها في الدرج العلوي.");
            }
        }
        else
        {
            Room(db, members, "receiving", false, ["dave", "admin"], [("dave", "The receiving desk opens at nine.")]);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void Room(
        ChatDbContext db, Dictionary<string, string> members, string name, bool restricted,
        string[] invitees, (string Handle, string Text)[] posts)
    {
        string[] local = invitees.Where(members.ContainsKey).Select(handle => members[handle])
            .Distinct(StringComparer.Ordinal).ToArray();
        if (local.Length == 0)
        {
            return;
        }

        var channel = ChatChannel.CreateChannel(name, null, restricted, local[0]);
        foreach (string id in local.Where(id => !channel.Members.Any(item => item.UserId == id)))
        {
            channel.AddMember(id, local[0]);
        }

        db.Channels.Add(channel);
        foreach (var (handle, text) in posts)
        {
            if (members.TryGetValue(handle, out var author))
            {
                Post(db, channel, author, text);
            }
        }
    }

    private static void Post(ChatDbContext db, ChatChannel channel, string author, string text)
    {
        if (channel.Members.Any(member => member.UserId == author))
        {
            var message = Message.Create(channel.Id, author, text);
            db.Messages.Add(message);
            channel.TouchLastMessage(message.CreatedAtUtc);
        }
    }
}
