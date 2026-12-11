"""Build a scratch test host against the actual already built release assemblies, offline."""
from pathlib import Path
import subprocess,os,sys,shutil,json,hashlib
ROOT=Path(__file__).resolve().parent
work=ROOT.parents[1]/'ud'
slot=sys.argv[1];assert slot in ['legacy','current']
src=work/'old/src/Host/GhaylStack.DbMigrator/bin/Release/net11.0' if slot=='legacy' else Path(sys.argv[2])/'src/Tests/Integration.Tests/bin/Release/net11.0'
dst=work/'integrated-probe'/slot;dst.mkdir(parents=True,exist_ok=True)
deps='GhaylStack.DbMigrator' if slot=='legacy' else 'Integration.Tests'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
if slot=='current':
 repo=Path(sys.argv[2])
 git=lambda *a:subprocess.check_output(['git','--no-optional-locks','-C',repo,*a]).decode().strip()
 from prepare import REVS,CANDIDATE;rev=git('rev-parse','HEAD');assert rev==REVS['followup'] and repo.resolve()==CANDIDATE
 assert not git('status','--porcelain')
else:rev=(work/'old/.source').read_text()
references=['GhaylStack.Framework.Caching','GhaylStack.Framework.Web','GhaylStack.Modules.Webhooks','StackExchange.Redis','Microsoft.Extensions.Caching.Hybrid','Hangfire.Core','Hangfire.PostgreSql','Npgsql','AWSSDK.S3','AWSSDK.Core','System.IdentityModel.Tokens.Jwt','Microsoft.IdentityModel.Tokens','Microsoft.IdentityModel.JsonWebTokens']
if slot=='current':references+=['Microsoft.AspNetCore.SignalR.Client','Microsoft.AspNetCore.SignalR.Client.Core','Microsoft.AspNetCore.TestHost','Microsoft.AspNetCore.Http.Connections.Client']
if slot=='current':references+=['Finbuckle.MultiTenant','Finbuckle.MultiTenant.Abstractions','GhaylStack.Framework.Core','GhaylStack.Framework.Persistence','GhaylStack.Framework.Shared','GhaylStack.Modules.Files.Contracts','GhaylStack.Modules.Files','Microsoft.EntityFrameworkCore.Abstractions','Microsoft.EntityFrameworkCore','Microsoft.EntityFrameworkCore.Relational','Npgsql.EntityFrameworkCore.PostgreSQL']
assert all((src/(n+'.dll')).is_file() for n in references)
(dst/'NuGet.Config').write_text('<configuration><packageSources><clear/></packageSources></configuration>')
project='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><DefineConstants>'+slot.upper()+'</DefineConstants><AssemblyName>RecoveryProbe</AssemblyName></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/>'
for n in references:project+='<Reference Include="'+n+'"><HintPath>'+str(src/(n+'.dll'))+'</HintPath><Private>false</Private></Reference>'
(dst/'RecoveryProbe.csproj').write_text(project+'</ItemGroup></Project>')
shutil.copyfile(ROOT/'Probe.cs',dst/'Program.cs')
env={**os.environ,'DOTNET_PROCESSOR_COUNT':'2','MSBUILDDISABLENODEREUSE':'1','DOTNET_CLI_TELEMETRY_OPTOUT':'1','DOTNET_GENERATE_ASPNET_CERTIFICATE':'false'}
p=subprocess.run(['dotnet','build','-c','Release','-m:1','--configfile',str(dst/'NuGet.Config')],cwd=dst,env=env,capture_output=True,timeout=700)
(dst/'build.log').write_bytes(p.stdout+p.stderr)
if p.returncode:
 print('\n'.join(x[:260] for x in p.stdout.decode(errors='replace').splitlines() if 'error ' in x)[:1500]);raise SystemExit(1)
out=dst/'run';out.mkdir(exist_ok=True)
for f in [*src.glob('*.dll'),src/(deps+'.deps.json'),src/(deps+'.runtimeconfig.json')]:
 target=out/f.name
 if not target.exists():shutil.copyfile(f,target)
 assert sha(target)==sha(f)
shutil.copyfile(dst/'bin/Release/net11.0/RecoveryProbe.dll',out/'RecoveryProbe.dll')
proof={'revision':rev,'slot':slot,'source_sha256':sha(ROOT/'Probe.cs'),'build_exit':p.returncode,'assembly_sha256':sha(out/'RecoveryProbe.dll'),'references':{n:sha(src/(n+'.dll')) for n in references},'runtime_deps':deps,'runtime_deps_sha256':sha(out/(deps+'.deps.json'))}
(ROOT/(slot+'-build.json')).write_text(json.dumps(proof,indent=2)+'\n')
print('built',slot,rev)
