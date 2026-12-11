"""Compare every candidate PostgreSQL snapshot to its EF design-time model without opening a database."""
from pathlib import Path
import subprocess,json,re,hashlib,os
root=Path(__file__).resolve().parent
read=lambda name:json.loads((root/name).read_text(encoding='utf-8-sig'))
b=read('binding.json');probe=read('current-build.json')
assert b['revision']==probe['revision']
out=root.parents[1]/'ud/integrated-probe/current/run'
assert hashlib.sha256((out/'RecoveryProbe.dll').read_bytes()).hexdigest()==probe['assembly_sha256']
source=Path(b['checkout'])/'src/Host/GhaylStack.Migrations.PostgreSQL'
expected={f.name.removesuffix('ModelSnapshot.cs') for f in source.rglob('*ModelSnapshot.cs')}
p=subprocess.run(['dotnet','exec','--depsfile','Integration.Tests.deps.json','--runtimeconfig','Integration.Tests.runtimeconfig.json','RecoveryProbe.dll','models'],cwd=out,env={**os.environ,'DOTNET_PROCESSOR_COUNT':'2','DOTNET_CLI_TELEMETRY_OPTOUT':'1'},capture_output=True,timeout=650)
rows=[dict(context=c,migrations=int(n),status=s) for c,n,s in re.findall(r'^MODEL (\w+) (\d+) (MATCH|PENDING)\s*$',p.stdout.decode(errors='replace'),re.M)]
result=dict(revision=b['revision'],exit=p.returncode,probe=probe['assembly_sha256'],snapshot_count=len(expected),contexts=rows)
(root/'models.json').write_text(json.dumps(result,indent=2)+'\n')
print(p.returncode,len(expected),len(rows))
assert p.returncode==0 and expected and {r['context'] for r in rows}==expected and all(r['status']=='MATCH' for r in rows)
