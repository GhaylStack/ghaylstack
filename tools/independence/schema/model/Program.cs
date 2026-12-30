using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

if (args.Length != 1 || !args[0].All(char.IsAsciiLetterOrDigit)) throw new ArgumentException("Scope");
var root = Directory.CreateDirectory(args[0]).FullName;
var revisions = new List<object>();
Read<GhaylStack.Framework.Eventing.Persistence.EventingDbContext>();
Read<GhaylStack.Modules.Auditing.Persistence.AuditDbContext>();
Read<GhaylStack.Modules.Billing.Data.BillingDbContext>();
Read<GhaylStack.Modules.Catalog.Data.CatalogDbContext>();
Read<GhaylStack.Modules.Chat.Data.ChatDbContext>();
Read<GhaylStack.Modules.Files.Data.FilesDbContext>();
Read<GhaylStack.Modules.Identity.Data.IdentityDbContext>();
Read<GhaylStack.Modules.Multitenancy.Data.TenantDbContext>();
Read<GhaylStack.Modules.Notifications.Data.NotificationsDbContext>();
Read<GhaylStack.Modules.Organizations.Data.OrganizationsDbContext>();
Read<GhaylStack.Modules.Tickets.Data.TicketsDbContext>();
Read<GhaylStack.Modules.Webhooks.Data.WebhookDbContext>();
Read<GhaylStack.Modules.Workflows.Data.WorkflowsDbContext>();
if (AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name=="GhaylStack.Migrations.PostgreSQL"))
    throw new InvalidOperationException("Unexpected migration input");
File.WriteAllText(Path.Combine(root,"inventory.json"),JsonSerializer.Serialize(revisions,new JsonSerializerOptions{WriteIndented=true}));

void Read<T>() where T:DbContext
{
    var type=typeof(T);
    using var context = OpenModel<T>();
    var graph = context.GetService<IDesignTimeModel>().Model;
    var store = graph.GetRelationalModel();
    var delta = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, store);
    var database = context.GetService<IMigrationsSqlGenerator>().Generate(delta, graph);
    if (!delta.Any() || !string.IsNullOrEmpty(context.Database.GetDbConnection().ConnectionString) ||
        database.Any(command => command.TransactionSuppressed))
        throw new InvalidOperationException(type.Name + " must generate transactional DDL offline");
    var services = new ServiceCollection();
    services.AddDbContextDesignTimeServices(context);
    var provider = Assembly.Load(context.Database.ProviderName!);
    var factory = provider.GetCustomAttribute<DesignTimeProviderServicesAttribute>()!;
    var tools = (IDesignTimeServices)Activator.CreateInstance(provider.GetType(factory.TypeName,true)!)!;
    tools.ConfigureDesignTimeServices(services);
    services.AddEntityFrameworkDesignTimeServices();
    using var container = services.BuildServiceProvider();
    var generator = container.GetRequiredService<IMigrationsCodeGeneratorSelector>().Select("C#");
    var scope = type.Name.Replace("DbContext", "", StringComparison.Ordinal);
    var ns = "GhaylStack.Migrations.PostgreSQL.Current." + scope;
    var snap = generator.GenerateSnapshot(ns, type, type.Name + "ModelSnapshot", graph);
    var fingerprint = new Dictionary<string,string>();
    void Store(string suffix, string body)
    {
        var name = scope + suffix;
        var bytes = Encoding.UTF8.GetBytes(body.ReplaceLineEndings("\n").TrimEnd() + "\n");
        fingerprint.Add(name, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var file = Path.Combine(root,name);
        if (File.Exists(file) && !File.ReadAllBytes(file).SequenceEqual(bytes))
            throw new IOException("Refusing to overwrite " + name);
        File.WriteAllBytes(file, bytes);
    }
    Store(".snapshot.txt",snap);
    Store(".sql",string.Join("\n",database.Select(c=>c.CommandText)));
    Store(".create.txt",context.Database.GenerateCreateScript());
    Store(".ops.txt",generator.GenerateMigration(ns, "Schema" + scope,delta,[]));
    var tables = store.Tables.Select(table=>new
    {
        table.Schema,table.Name,Columns=table.Columns.Select(column=>new
        {
            column.Name,column.IsNullable,column.StoreType,column.DefaultValueSql,column.ComputedColumnSql
        }),
        Indexes=table.Indexes.Select(index=>index.Name),
        ForeignKeys=table.ForeignKeyConstraints.Select(fk=>fk.Name)
    });
    revisions.Add(new {Context=type.FullName,Scope=scope,Assembly=type.Assembly.GetName().Name,
        Namespace=ns,Tables=tables,Files=fingerprint,Operations=delta.Count,Statements=database.Count});
    Console.WriteLine($"{type.Name} {store.Tables.Count()} tables, {delta.Count} operations, {database.Count} commands");
}

static T OpenModel<T>() where T:DbContext
{
    var metadata = typeof(Program).Assembly.GetName().Name!;
    var config = new DbContextOptionsBuilder<T>().UseNpgsql(npgsql=>npgsql.MigrationsAssembly(metadata)).Options;
    if (typeof(T).GetConstructor([typeof(DbContextOptions<T>)]) is not null)
        return (T)Activator.CreateInstance(typeof(T), config)!;
    var tenant = new AppTenantInfo("offline", "offline") { IsActive=true };
    var catalog = new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant);
    var settings = Options.Create(new DatabaseOptions{MigrationsAssembly=metadata});
    return (T)Activator.CreateInstance(typeof(T),catalog,config,settings,new OfflineHost())!;
}

internal sealed class OfflineHost : IHostEnvironment
{
    public string EnvironmentName {get;set;}="SchemaCheck";
    public string ApplicationName {get;set;}="SchemaReader";
    public string ContentRootPath {get;set;}=AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
}
