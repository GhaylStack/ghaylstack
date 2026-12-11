"""Run the candidate drill in throwaway Linux runner directories and print only verified fields."""
from pathlib import Path
import json, os, shutil, subprocess, sys, tempfile, time
base=Path(os.environ['RUNNER_TEMP'])/'ghayl-recovery'
root=base/'integrate/recovery'
product=root.parent/'aspire'
old=base/'ud/old'
git_repo=Path.cwd()
sha='f46ca14700a1e87a8edc99824a01825b878041b1'
legacy='c8b4c31e7d06aa97d5cd678dcf9ffc72e8ff6918'
def run(*args,cwd=root,quiet=False):
    print(Path(str(args[0])).name, args[1] if len(args)>1 else '',flush=True)
    return subprocess.run(args,cwd=cwd,check=True,stdout=subprocess.DEVNULL if quiet else None)
def read(*args,cwd=root):
    return subprocess.check_output(args,cwd=cwd,text=True).strip()
def record(name,data):
    (root/name).write_text(json.dumps(data,indent=2))
def field(name):return json.loads((root/name).read_text(encoding='utf-8-sig'))
os.umask(0o077)
shutil.copytree(git_repo/'.github/r3-recovery',root)
for path,rev in [(product,sha),(old,legacy)]:
    path.parent.mkdir(parents=True,exist_ok=True)
    run('git','clone','--shared','--no-checkout',str(git_repo),str(path))
    run('git','checkout','--detach',rev,cwd=path)
    assert read('git','rev-parse','HEAD',cwd=path)==rev
    assert not read('git','status','--porcelain',cwd=path)
assert read('uname','-m')=='x86_64'
assert read('docker','info','--format','{{.KernelVersion}}')==read('uname','-r')
assert not read('docker','ps','-aq')
run(sys.executable,'build.py',sha)
run('pwsh','-NoProfile','-File','bind.ps1',str(product),sha)
assert all(r['version'].startswith('1.1.0') for r in field('binding.json')['assemblies'] if r['name'].startswith('GhaylStack.'))
assert read('git','rev-parse','v1.0.2^{commit}',cwd=product)==legacy
project='src/Host/GhaylStack.DbMigrator/GhaylStack.DbMigrator.csproj'
# The historical migrator retains the advisories reported by .NET audit.
# This exception affects only reconstruction of the old, isolated synthetic fixture.
run('dotnet','build',project,'-c','Release','-m:1','-p:WarningsNotAsErrors=NU1902%3BNU1903',cwd=old)
(old/'.source').write_text(legacy)
for slot in ['legacy','current']:run(sys.executable,'prepare_probe.py',slot,str(product))
run(sys.executable,'models.py')
tree=':src/Host/GhaylStack.Migrations.PostgreSQL'
record('migration-tree.json',dict(historical=read('git','rev-parse',legacy+tree,cwd=product),candidate=read('git','rev-parse',sha+tree,cwd=product)))
images={'revision':sha}
for key,name,context in [('postgres','postgres','postgres'),('redis','valkey-alpine','maintenance'),('s3','rustfs','maintenance')]:
    iid=base/(key+'.image')
    run('docker','build','--target',name,'--iidfile',str(iid),str(product/'deploy/docker'/context),quiet=True)
    images[key]=iid.read_text().strip()
record('images.json',images)
run(sys.executable,'-B','independent.py','--pre')
proc=subprocess.Popen([sys.executable,'-B','drill.py'],cwd=root)
receipt=None
try:
    for _ in range(120):
        found=list(root.glob('r3g05-*.json'))
        if found:
            receipt,=found
            break
        if proc.poll() is not None:break
        time.sleep(1)
    assert receipt
    run(sys.executable,'-B','advance.py',receipt.stem,*['+'+a for a in 'stores seed verify backup interrupt restore reopen recover complete'.split()])
    assert proc.wait(timeout=150)==0
    run(sys.executable,'-B','independent.py',receipt.name)
finally:
    if proc.poll() is None and receipt:
        (root/(receipt.stem+'.cmd')).write_text('finish')
        try:proc.wait(timeout=100)
        except subprocess.TimeoutExpired:proc.terminate()
    if receipt:
        j=field(receipt.name)
        for a in j.get('actions',[]):
            print(a['action'],a.get('ok'),a.get('lines',[]),flush=True)
        print('drill',j.get('stage'),j.get('passed'),j.get('cleanup_verified'),j.get('lines',[]),flush=True)
        for a in j.get('actions',[]):
            if a.get('ok')==False:
                print('failed checks',[(r.get('slot'),r.get('what'),r.get('exit')) for r in a.get('probes',[])])
assert j['passed'] and j['cleanup_verified']
import hashlib
public={'source':sha,'from':legacy,'workflow':os.environ['GITHUB_RUN_ID'],'images':images,
        'models':field('models.json')['contexts'],'migration_tree':field('migration-tree.json'),
        'steps':[(a['action'],a['ok']) for a in j['actions']],'migrator':field('binding.json')['migrator_sha256'],
        'dump_bytes':j['dump_bytes'],'passed':j['passed'],'cleanup_verified':j['cleanup_verified'],
        'receipt_sha256':hashlib.sha256(receipt.read_bytes()).hexdigest()}
(base/'verified.json').write_text(json.dumps(public,indent=2))
