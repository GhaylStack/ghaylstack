"""Synthetic recovery coordinator. No input connection strings, external endpoints or production backups."""
from pathlib import Path
import sys,os,json,secrets,time,hashlib,subprocess,re,traceback,datetime,urllib.request,io,tarfile
ROOT=Path(__file__).resolve().parent

import upgrade as u
from upgrade import docker,txt,sql,need,mark,save,sha,migrate,snapshot,compare,report
u.ROOT=ROOT
N,L=u.N,u.LABEL+'-stores'
images={k:u.pinned[k] for k in ('redis','s3')}
report.update(harness_sha256=sha(Path(__file__).read_bytes()),postgres_helper_sha256=sha(Path(u.__file__).read_bytes()),store_images=images,actions=[])
creds={'VALKEYCLI_AUTH':secrets.token_hex(28),'RUSTFS_ACCESS_KEY':secrets.token_hex(11),'RUSTFS_SECRET_KEY':secrets.token_hex(25),'PROBE_MASTER':secrets.token_hex(32)}
state={'stores':{},'backups':{},'phase':'start','proof':{}}
def d(*args,data=None,expose=()):
    env={**os.environ,**{k:creds[k] for k in expose}}
    p=subprocess.run(['docker',*args],input=data,env=env,capture_output=True,timeout=550)
    need(p.returncode==0,'docker '+args[0]+' failed')
    return p.stdout
def owned(kind,fmt):
    return txt(*kind,'--filter','label='+L,'--format',fmt).splitlines()
def remove_stores():
    for row in owned(['ps','-a','--no-trunc'],'{{.ID}} {{.Names}}'):
        cid,name=row.split()
        need(name in [N+'-'+k+'-'+phase for k in images for phase in ('original','recovery')] and re.fullmatch('[a-f0-9]{64}',cid),'ownership')
        docker('rm','-f','-v',cid)
    state['stores']={}
def cleanup():
    remove_stores()
    for vol in owned(['volume','ls'],'{{.Name}}'):
        need(vol in [N+'-'+k+'-'+phase+'-data' for k in images for phase in ('original','recovery')],'volume ownership')
        docker('volume','rm',vol)
    need(not owned(['ps','-a'],'{{.ID}}') and not owned(['volume','ls'],'{{.Name}}'),'store cleanup')
    u.cleanup()
def setup():
    mark('create isolated PostgreSQL fixture')
    docker('network','create','--label',u.LABEL,N)
    cid,port=u.start('original')
    state.update(cid=cid,port=port)
    migrate('old',port,'apply','--seed')
    migrate('old',port,'seed-demo')
    props={'Id':'isolated','Identifier':'isolated','Name':'Isolated','AdminEmail':'admin@isolated.example','ConnectionString':u.dsn(port,'isolated')}
    literal=json.dumps(props).replace("'","''")
    sql(cid,'shared','''INSERT INTO tenant."Tenants" SELECT (jsonb_populate_record(NULL::tenant."Tenants",to_jsonb(t) || '%s'::jsonb)).* FROM tenant."Tenants" t WHERE t."Id"='root';
INSERT INTO identity."UserGroups" ("UserId","GroupId","TenantId") SELECT u."Id",g."Id",u."TenantId" FROM identity."Users" u JOIN identity."Groups" g ON g."TenantId"=u."TenantId" WHERE u."TenantId"='acme' ORDER BY u."Id",g."Id" LIMIT 1 ON CONFLICT DO NOTHING;'''%literal)
    migrate('old',port,'apply','--seed','--tenant','isolated')
    state['phase']='legacy'
def main():
    print(N,flush=True);save()
    try:
        setup()
        deadline=time.monotonic()+7200
        cmd=ROOT/(N+'.cmd')
        while time.monotonic()<deadline:
            if not cmd.is_file():time.sleep(2);continue
            action=cmd.read_text(encoding='utf-8-sig').strip();cmd.unlink()
            if action=='finish':break
            need(action in ('stores','seed','verify','backup','interrupt','restore','reopen','recover','complete','resetstores'),'unknown action')
            stage=ROOT/'stages.py'
            event={'action':action,'stage_sha256':sha(stage.read_bytes()),'started':datetime.datetime.now(datetime.timezone.utc).isoformat()}
            report['actions'].append(event)
            try:
                mark(action)
                exec(compile(stage.read_bytes(),str(stage),'exec'),globals())
                globals()['dispatch'](action)
                event['ok']=True
            except Exception as exc:
                event['ok']=False
                event['failure']=str(exc)[:120] if isinstance(exc,RuntimeError) else type(exc).__name__
                event['lines']=[Path(x.filename).name+':'+str(x.lineno) for x in traceback.extract_tb(exc.__traceback__)[-4:]]
            event['phase']=state['phase'];event['finished']=datetime.datetime.now(datetime.timezone.utc).isoformat()
            save();print(action,event['ok'],flush=True)
            if report['passed']:break
    except Exception as exc:
        report['failure']=str(exc)[:120] if isinstance(exc,RuntimeError) else type(exc).__name__
        report['lines']=[Path(x.filename).name+':'+str(x.lineno) for x in traceback.extract_tb(exc.__traceback__)[-4:]]
    finally:
        try:cleanup();report['cleanup_verified']=True
        except Exception:report['cleanup_verified']=False;report['passed']=False
        report['finished']=datetime.datetime.now(datetime.timezone.utc).isoformat();save()
    return 0 if report['passed'] else 1
if __name__=='__main__':raise SystemExit(main())
