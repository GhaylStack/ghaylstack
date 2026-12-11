using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using GhaylStack.Framework.Caching;
using GhaylStack.Modules.Webhooks.Services;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.States;
using StackExchange.Redis;
using Npgsql;
using Amazon.S3;
using Amazon.S3.Model;
#if CURRENT
using Microsoft.EntityFrameworkCore;
using GhaylStack.Framework.Web.Realtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
#endif

public class Program
{
    static string E(string name)=>Environment.GetEnvironmentVariable(name)??throw new Exception();
    static string stage="startup";
    static void Need(bool ok){if(!ok)throw new InvalidOperationException();}
    static void Pass(string name)=>Console.WriteLine("PROOF "+name);
    static string Value(string key)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(E("MASTER")+key)));
    static IConfiguration Config(string prefix="")=>new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
        ["CachingOptions:Redis"]=E("REDIS"),["CachingOptions:KeyPrefix"]=prefix,["CachingOptions:EnableSsl"]="false",
        ["CachingOptions:DefaultExpiration"]="05:00:00",["CachingOptions:DefaultLocalCacheExpiration"]="00:00:30"
    }).Build();
    static ServiceProvider Provider(string prefix=""){
        var s=new ServiceCollection();var cfg=Config(prefix);
        s.AddSingleton<IConfiguration>(cfg);s.AddLogging(x=>x.ClearProviders());s.AddOptions();
        s.AddHeroCaching(cfg);return s.BuildServiceProvider();
    }
    static async Task<object?> Db(string sql,params object[] values){
        await using var c=new NpgsqlConnection(E("DATABASE"));await c.OpenAsync();
        await using var cmd=new NpgsqlCommand(sql,c);
        foreach(var value in values)cmd.Parameters.Add(new NpgsqlParameter{Value=value});
        return await cmd.ExecuteScalarAsync();
    }
    static async Task<string> Read(string key)=>(string)(await Db("select v from recovery.fixture where k=$1",key))!;
    static async Task Save(string key,string value)=>await Db("insert into recovery.fixture(k,v) values($1,$2) on conflict(k) do update set v=excluded.v",key,value);
    static async Task<bool> Has(string key)=>(bool)(await Db("select exists(select 1 from recovery.fixture where k=$1)",key))!;
    static AmazonS3Client S3()=>new(E("ACCESS"),E("SECRET"),new AmazonS3Config{ServiceURL=E("ENDPOINT"),ForcePathStyle=true,AuthenticationRegion="us-east-1",MaxErrorRetry=1});
    const string Bucket="ghaylstack-uploads";
    static async Task Put(AmazonS3Client s,string key,string value)=>await s.PutObjectAsync(new PutObjectRequest{BucketName=Bucket,Key=key,ContentBody=value});
    static async Task<string> Get(AmazonS3Client s,string key){
        using var response=await s.GetObjectAsync(Bucket,key);using var sr=new StreamReader(response.ResponseStream);return await sr.ReadToEndAsync();
    }
    static async Task<string> Signed(AmazonS3Client s,string key)=>await s.GetPreSignedURLAsync(new GetPreSignedUrlRequest{BucketName=Bucket,Key=key,Protocol=Amazon.S3.Protocol.HTTP,Expires=DateTime.UtcNow.AddHours(4)});
    static async Task VerifyObjects(AmazonS3Client s){
        using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false});
        foreach(var tenant in new[]{"acme","isolated"}){
            var key="private/"+tenant+"/sample.txt";
            Need(await Get(s,key)==Value(tenant));
            using var response=await http.GetAsync(E("ENDPOINT")+"/"+Bucket+"/"+key);
            Need(response.StatusCode==HttpStatusCode.Forbidden);
            Need(await http.GetStringAsync(await Signed(s,key))==Value(tenant));
            Need(await http.GetStringAsync(await Read("signed-"+tenant))==Value(tenant));
        }
        Need(await http.GetStringAsync(E("ENDPOINT")+"/"+Bucket+"/public/sample.txt")=="synthetic public fixture");
        Pass("private-direct-denied-original-and-fresh-presigned-reads-public-control");
    }
    static TicketDataFormat Tickets(IDataProtectionProvider dp)=>new(dp.CreateProtector("Ghayl.Recovery.SyntheticTicket"));
    static SymmetricSecurityKey Key(string name="jwt")=>new(Convert.FromHexString(Value(name)));
    static string MakeJwt()=>new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("synthetic-local","synthetic-client",
        new[]{new Claim("tenant","acme")},DateTime.UtcNow.AddMinutes(-1),DateTime.UtcNow.AddHours(4),new SigningCredentials(Key(),SecurityAlgorithms.HmacSha256)));
    static ClaimsPrincipal Validate(string token,SymmetricSecurityKey key)=>new JwtSecurityTokenHandler().ValidateToken(token,new TokenValidationParameters{
        ValidateIssuer=true,ValidIssuer="synthetic-local",ValidateAudience=true,ValidAudience="synthetic-client",ValidateLifetime=true,
        ValidateIssuerSigningKey=true,IssuerSigningKey=key,ValidAlgorithms=new[]{SecurityAlgorithms.HmacSha256}},out _);
    public static async Task RecordOnce(){
        await Db("insert into recovery.deliveries(note) values('observed')");
    }
    static JobStorage Jobs(){
        GlobalConfiguration.Configuration.UsePostgreSqlStorage(o=>o.UseNpgsqlConnection(E("DATABASE")));
        return JobStorage.Current;
    }
    static async Task RunJobs(){
        var storage=Jobs();var monitor=storage.GetMonitoringApi();var id=await Read("job");
        Need(monitor.JobDetails(id).History.First().StateName=="Scheduled");
        var options=new BackgroundJobServerOptions{WorkerCount=1,SchedulePollingInterval=TimeSpan.FromSeconds(1),ShutdownTimeout=TimeSpan.FromSeconds(20)};
        using(var a=new BackgroundJobServer(options,storage))
        using(var b=new BackgroundJobServer(options,storage)){
            for(int i=0;i<150 && monitor.JobDetails(id).History.First().StateName!="Succeeded";i++)await Task.Delay(1000);
            Need(monitor.JobDetails(id).History.First().StateName=="Succeeded");
        }
        using(var c=new BackgroundJobServer(options,storage))await Task.Delay(4500);
        Need((long)(await Db("select count(*) from recovery.deliveries"))! ==1L);
        Pass("restored-scheduled-job-succeeded-single-observed-effect-two-workers-and-restart");
    }
    static async Task Run(string action){
        stage="host";
        if(action=="jobs"){stage="jobs";await RunJobs();return;}
#if CURRENT
        if(action=="models"){stage="models";CheckModels();return;}
        if(action=="signal"){stage="signal";await Signal();return;}
#endif
        await using var provider=Provider();var dp=provider.GetRequiredService<IDataProtectionProvider>();
        var protector=new WebhookSecretProtector(dp);
        var cache=provider.GetRequiredService<HybridCache>();
        var redis=provider.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        using var s=S3();
        if(action=="seed"){
            stage="schema";
            await Db("create schema if not exists recovery;create table if not exists recovery.fixture(k text primary key,v text not null);create table if not exists recovery.deliveries(note text not null)");
            stage="store";
            if((await s.ListBucketsAsync()).Buckets?.Any(b=>b.BucketName==Bucket)!=true)await s.PutBucketAsync(new PutBucketRequest{BucketName=Bucket});
            stage="policy";
            await s.PutBucketPolicyAsync(new PutBucketPolicyRequest{BucketName=Bucket,Policy="""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":["*"]},"Action":["s3:GetObject"],"Resource":["arn:aws:s3:::ghaylstack-uploads/public/*"]}]}"""});
            stage="objects";
            await Put(s,"public/sample.txt","synthetic public fixture");
            foreach(var t in new[]{"acme","isolated"}){
                var key="private/"+t+"/sample.txt";await Put(s,key,Value(t));await Save("signed-"+t,await Signed(s,key));
            }
            stage="protect";
            await Save("webhook",protector.Protect(Value("hook"))!);
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("tenant","acme")},"fixture")),"fixture");
            await Save("ticket",Tickets(dp).Protect(ticket));
            await Save("jwt",MakeJwt());
            stage="cache";
            await cache.SetAsync("recovery:acme",Value("cache"),new HybridCacheEntryOptions{Expiration=TimeSpan.FromHours(4)});
            stage="schedule";
            if(!await Has("job")){
                var id=new BackgroundJobClient(Jobs()).Schedule(()=>RecordOnce(),TimeSpan.FromSeconds(2));
                await Save("job",id);
            }
            Pass("fixture-created");return;
        }
        if(action=="drift"){
            stage="drift";
            await Save("after-cut","new");
            await redis.StringSetAsync("after-cut","new");
            await Put(s,"private/acme/sample.txt","changed after backup");
            Need(await Has("after-cut")&&await redis.KeyExistsAsync("after-cut")&&await Get(s,"private/acme/sample.txt")=="changed after backup");
            Pass("post-backup-writes-observed");return;
        }
        Need(action=="verify");
        stage="object-check";
        await VerifyObjects(s);
        stage="drift-check";Need(!await Has("after-cut")&&!await redis.KeyExistsAsync("after-cut"));Pass("post-cut-markers-absent");
        stage="unprotect";
        Need(await redis.KeyExistsAsync("DataProtection-Keys"));
        Need(protector.Unprotect(await Read("webhook"))==Value("hook"));
        Need(Tickets(dp).Unprotect(await Read("ticket"))?.Principal.FindFirst("tenant")?.Value=="acme");
        var jwt=await Read("jwt");Need(Validate(jwt,Key()).FindFirst("tenant")?.Value=="acme");
        bool rejected=false;try{Validate(jwt,Key("other"));}catch(SecurityTokenException){rejected=true;}Need(rejected);
        Pass("historical-webhook-decrypt-ticket-and-jwt-with-retained-external-signing-key-wrong-key-rejected");
        stage="cache-check";
        Need(await cache.GetOrCreateAsync("recovery:acme",_=>ValueTask.FromResult("miss"),new HybridCacheEntryOptions{Flags=HybridCacheEntryFlags.DisableUnderlyingData})==Value("cache"));
        Need(await cache.GetOrCreateAsync("recovery:isolated",_=>ValueTask.FromResult("miss"),new HybridCacheEntryOptions{Flags=HybridCacheEntryFlags.DisableUnderlyingData})!=Value("cache"));
        Pass("hybrid-cache-hit-and-neighbor-miss");
        stage="schedule-check";
        var monitor=Jobs().GetMonitoringApi();
        Need(monitor.JobDetails(await Read("job")).History.First().StateName=="Scheduled");
        Need((long)(await Db("select count(*) from recovery.deliveries"))! ==0L);
        Pass("pending-job-no-effect-before-workers");
#if CURRENT
        stage="tenant-files";await TenantFiles(s);
#endif
    }
#if CURRENT
    static void CheckModels(){
        const string provider="GhaylStack.Migrations.PostgreSQL";
        const string cs="Host=127.0.0.1;Port=1;Database=never_opened;Timeout=1";
        using var host=Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder().Build();
        var environment=host.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>();
        var settings=Microsoft.Extensions.Options.Options.Create(new GhaylStack.Framework.Shared.Persistence.DatabaseOptions{Provider="postgresql",ConnectionString=cs,MigrationsAssembly=provider});
        var assembly=System.Reflection.Assembly.Load(provider);
        var snapshots=assembly.GetTypes().Where(t=>!t.IsAbstract&&typeof(Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot).IsAssignableFrom(t)).OrderBy(t=>t.Name).ToArray();
        Need(snapshots.Length>0);
        bool passed=true;
        foreach(var snap in snapshots){
            var type=snap.GetCustomAttributes(typeof(Microsoft.EntityFrameworkCore.Infrastructure.DbContextAttribute),false).Cast<Microsoft.EntityFrameworkCore.Infrastructure.DbContextAttribute>().Single().ContextType;
            var builder=(DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(type))!;
            builder.UseNpgsql(cs,o=>o.MigrationsAssembly(provider));
            object[] args=type.GetConstructors().Single().GetParameters().Length==1?[builder.Options]:[new Accessor("root",cs),builder.Options,settings,environment];
            using var db=(DbContext)Activator.CreateInstance(type,args)!;
            var loaded=Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsAssembly>(db);
            Need(loaded.ModelSnapshot?.GetType()==snap);
            var changed=db.Database.HasPendingModelChanges();
            Console.WriteLine("MODEL "+type.Name+" "+db.Database.GetMigrations().Count()+" "+(changed?"PENDING":"MATCH"));
            passed&=!changed;
        }
        Need(passed);
    }
    sealed class Accessor(string id,string cs):Finbuckle.MultiTenant.Abstractions.IMultiTenantContextAccessor<GhaylStack.Framework.Shared.Multitenancy.AppTenantInfo>{
        public Finbuckle.MultiTenant.Abstractions.IMultiTenantContext<GhaylStack.Framework.Shared.Multitenancy.AppTenantInfo> MultiTenantContext{get;}=new Finbuckle.MultiTenant.Abstractions.MultiTenantContext<GhaylStack.Framework.Shared.Multitenancy.AppTenantInfo>(new(id,id,cs,"owner@fixture.example",id));
        Finbuckle.MultiTenant.Abstractions.IMultiTenantContext Finbuckle.MultiTenant.Abstractions.IMultiTenantContextAccessor.MultiTenantContext=>MultiTenantContext;
    }
    static async Task TenantFiles(AmazonS3Client s){
        using var host=Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder().Build();
        var environment=host.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>();
        foreach(var tenant in new[]{"acme","globex","isolated","root"}){
            var cs=new NpgsqlConnectionStringBuilder(E("DATABASE")){Database=tenant=="isolated"?"isolated":"shared"}.ConnectionString;
            var opts=new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<GhaylStack.Modules.Files.Data.FilesDbContext>().UseNpgsql(cs).Options;
            var settings=Microsoft.Extensions.Options.Options.Create(new GhaylStack.Framework.Shared.Persistence.DatabaseOptions{Provider="postgresql",ConnectionString=cs,MigrationsAssembly="GhaylStack.Migrations.PostgreSQL"});
            await using var db=new GhaylStack.Modules.Files.Data.FilesDbContext(new Accessor(tenant,cs),opts,settings,environment);
            var keys=await db.FileAssets.Where(f=>f.OwnerType=="RecoveryFixture").Select(f=>f.StorageKey).ToListAsync();
            if(tenant=="globex"||tenant=="root"){Need(keys.Count==0);continue;}
            Need(keys.Single()=="private/"+tenant+"/sample.txt"&&await Get(s,keys.Single())==Value(tenant));
        }
        Pass("files-db-tenant-filters-shared-and-dedicated-restored-object-link");
    }
    public sealed class ProbeHub:Hub{public Task Join()=>Groups.AddToGroupAsync(Context.ConnectionId,"tenant:a");}
    static WebApplication Replica(string prefix){
        var b=WebApplication.CreateBuilder();b.WebHost.UseTestServer();b.Logging.ClearProviders();
        b.Configuration.Sources.Clear();b.Configuration.AddConfiguration(Config(prefix));b.Services.AddHeroRealtime(b.Configuration);
        var app=b.Build();app.MapHub<ProbeHub>("/probe");return app;
    }
    static async Task Signal(){
        await using var a=Replica("");await using var b=Replica("");await using var c=Replica("other:prod");
        await a.StartAsync();await b.StartAsync();await c.StartAsync();
        var sender=a.Services.GetRequiredService<IHubContext<ProbeHub>>();var other=c.Services.GetRequiredService<IHubContext<ProbeHub>>();
        await using var client=new HubConnectionBuilder().WithUrl(new Uri(b.GetTestServer().BaseAddress,"/probe"),o=>{
            o.Transports=HttpTransportType.LongPolling;o.HttpMessageHandlerFactory=_=>b.GetTestServer().CreateHandler();
        }).Build();
        var seen=new ConcurrentQueue<string>();using var delivered=new SemaphoreSlim(0);
        using var sub=client.On<string>("notice",msg=>{seen.Enqueue(msg);delivered.Release();});
        foreach(var msg in new[]{"connected","reconnected"}){
            await client.StartAsync();await client.InvokeAsync("Join");
            await other.Clients.Group("tenant:a").SendAsync("notice","other-app");
            await sender.Clients.Group("tenant:b").SendAsync("notice","other-group");
            await sender.Clients.Group("tenant:a").SendAsync("notice",msg);
            Need(await delivered.WaitAsync(TimeSpan.FromSeconds(30)));await Task.Delay(400);await client.StopAsync();
        }
        Need(seen.SequenceEqual(new[]{"connected","reconnected"}));
        Pass("restored-valkey-two-replicas-reconnect-other-group-and-app-excluded");
    }
#endif
    public static async Task<int> Main(string[] args){
        try{await Run(args.Single());return 0;}
        catch(Exception e){
            Console.WriteLine("FAIL "+stage+" "+e.GetType().Name+" "+(e is AmazonS3Exception a?a.ErrorCode:"")+" "+e.InnerException?.GetType().Name);
            foreach(var frame in new System.Diagnostics.StackTrace(e).GetFrames().Take(4))Console.WriteLine("FRAME "+frame.GetMethod()?.Name);
            return 1;
        }
    }
}
