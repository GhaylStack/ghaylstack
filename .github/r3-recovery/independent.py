"""Independent read-only check. Pass --pre to inspect the input evidence while recovery is underway."""
from pathlib import Path
import hashlib,json,subprocess as sp,sys,urllib.request as u,collections
d=Path(__file__).resolve().parent
w=d.parents[1]/'ud'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(name):return json.loads((d/name).read_text(encoding='utf-8-sig'))
bind=read('binding.json');repo=Path(bind['checkout'])
def git(*args):return sp.check_output(['git','-C',repo,*args]).decode().strip()
new=read('build.json')['source']
old='c8b4c31e7d06aa97d5cd678dcf9ffc72e8ff6918'
assert bind['clean'] and bind['revision']==new
assert git('rev-parse','v1.0.2^{commit}')==old
assert git('rev-parse',new+'^{tree}')==read('build.json')['tree']
if '--hosted' in sys.argv:
 tree=read('hosted-tree.json');assert tree['source']==new and tree['tree']==read('build.json')['tree']
 assert tree['checkout']==new or tree['parents'][1]==new
 sp.run([sys.executable,'-B',str(d/'verify-hosted.py')],check=True)
 selected=read('hosted-g05.json')
 assert selected['source']==new and len(selected['classes'])==26 and selected['passed']>0
 print('Bound hosted regression subset',selected['passed'])
else:print('Local recovery only. Hosted regression evidence excluded.')
prefix='src/Host/GhaylStack.Migrations.PostgreSQL'
t=git('rev-parse',new+':'+prefix);assert t==git('rev-parse',old+':'+prefix)==read('migration-tree.json')['candidate']
models=read('models.json');assert models['revision']==new and models['exit']==0 and models['probe']==read('current-build.json')['assembly_sha256']
snap={Path(f).name.removesuffix('ModelSnapshot.cs') for f in git('ls-tree','-r','--name-only',new,'--',prefix).splitlines() if f.endswith('ModelSnapshot.cs')}
assert len(snap)==models['snapshot_count']==13 and snap=={x['context'] for x in models['contexts']} and all(x['status']=='MATCH' for x in models['contexts'])
print('matching migration tree',t,'snapshot contexts',len(snap),'migration entries',sum(x['migrations'] for x in models['contexts']))
base=repo/'src/Host/GhaylStack.DbMigrator/bin/Release/net11.0'
for i in bind['assemblies']:
 out=base if i['output']=='GhaylStack.DbMigrator.dll' else repo/'src/Tests/Integration.Tests/bin/Release/net11.0'
 assert new in i['version'] and sha(out/i['name'])==i['sha256']
print('exact bound assembly files',len(bind['assemblies']))
dll={}
for slot,ref in [('legacy',old),('current',new)]:
 p=read(slot+'-build.json');assert p['revision']==ref and p['build_exit']==0
 out=w/'integrated-probe'/slot/'run'
 assert sha(out/'RecoveryProbe.dll')==p['assembly_sha256']
 assert sha(out/(p['runtime_deps']+'.deps.json'))==p['runtime_deps_sha256']
 for n,h in p['references'].items():assert sha(out/(n+'.dll'))==h
 directory=w/'old/src/Host/GhaylStack.DbMigrator/bin/Release/net11.0' if slot=='legacy' else base
 dll[ref]=sha(directory/'GhaylStack.DbMigrator.dll');print(slot,len(p['references']),'references, manifest, probe, migrator',dll[ref])
if '--pre' in sys.argv:sys.exit()
f=d/sys.argv[1];j=read(f.name)
sp.run([sys.executable,'-B',str(d/'verify.py'),f.name],check=True)
assert j['finished'] and j['cleanup_verified'] and j['stage']=='complete'
assert all(x['assembly_sha256']==dll[j['sources'][x['revision']]] for x in j['steps'])
assert next(x['interruption'] for x in j['actions'] if x['action']=='interrupt')['assembly_sha256']==dll[new]
success=[a for a in j['actions'] if a['ok']]
assert [a['action'] for a in success][-7:]==['verify','backup','interrupt','restore','reopen','recover','complete']
assert all(j['dump_bytes'][k]>0 for k in ['shared','isolated'])
print('cold stores',j['cold_restore'])
for k in ['shared','isolated']:print(k,{x:j['before'][k][x] for x in ['table_count','sequence_count','migration_count']})
print('receipt SHA256',sha(f))
print('PASS. Read-only receipt and local hash verification. Synthetic scope only.')
