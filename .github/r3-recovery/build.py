"""Build Release inputs from the coordinator-approved exact commit in the local empty clone."""
from pathlib import Path
import re,json,subprocess,sys,os,hashlib
root=Path(__file__).resolve().parent
repo=root.parent/'aspire'
sha=sys.argv[1]
assert re.fullmatch('[0-9a-f]{40}',sha)
git=lambda *a:subprocess.check_output(['git','--no-optional-locks','-C',repo,*a],text=True).strip()
if not (repo/'global.json').exists():
 assert {f.name for f in repo.iterdir()}=={'.git'}
 git('fetch','--no-tags','origin',sha)
 git('checkout','--detach',sha)
assert git('rev-parse','HEAD')==sha and not git('status','--porcelain')
env={**os.environ,'DOTNET_PROCESSOR_COUNT':'2','DOTNET_CLI_TELEMETRY_OPTOUT':'1','DOTNET_GENERATE_ASPNET_CERTIFICATE':'false','MSBUILDDISABLENODEREUSE':'1'}
receipt=root/'build.json'
j=json.loads(receipt.read_text()) if receipt.exists() else {'source':sha,'tree':git('rev-parse','HEAD^{tree}'),'sdk':subprocess.check_output(['dotnet','--version'],cwd=repo,env=env,text=True).strip(),'steps':[]}
assert j['source']==sha
for proj in ['src/Host/GhaylStack.DbMigrator/GhaylStack.DbMigrator.csproj','src/Tests/Integration.Tests/Integration.Tests.csproj']:
 for args in [['restore',proj,'--disable-parallel','-m:1'],['build',proj,'-c','Release','--no-restore','-m:1']]:
  if any(r['args']==args and r['exit']==0 for r in j['steps']):continue
  print(*args,flush=True)
  p=subprocess.run(['dotnet',*args],cwd=repo,env=env,capture_output=True,timeout=3000)
  log=p.stdout+p.stderr
  private=root.parents[1]/('private-startup-'+sha[:10])/'recovery'
  private.mkdir(parents=True,exist_ok=True)
  (private/('build-'+str(len(j['steps']))+'.log')).write_bytes(log)
  row=dict(args=args,exit=p.returncode,log_sha256=hashlib.sha256(log).hexdigest(),diagnostic_codes=sorted(set(re.findall(r'\b(?:NU|MSB|CS|NETSDK|CA)\d{3,5}\b',log.decode(errors='replace')))))
  j['steps'].append(row);receipt.write_text(json.dumps(j,indent=2)+'\n')
  print(row['exit'],row['diagnostic_codes'],flush=True)
  if p.returncode:raise SystemExit(p.returncode)
assert not git('status','--porcelain')
