"""Disposable synthetic v1.0.2 -> candidate -> restore rehearsal. No operator DB accepted."""
from prepare import ROOT,WORK,REVS,CANDIDATE
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,os,re,secrets,subprocess,time,traceback
from decimal import Decimal
pinned=json.loads((ROOT/'images.json').read_text(encoding='utf-8-sig'))
assert pinned['revision']==REVS['followup'] and all(re.fullmatch('sha256:[0-9a-f]{64}',pinned[k]) for k in ('postgres','redis','s3'))
IMAGE=pinned['postgres']
RUN=secrets.token_hex(9)
LABEL="ghayl.r3.upgrade="+RUN
N="r3g05-"+RUN
DBS=("shared","isolated")
PWD=secrets.token_hex(28)
APP_PWD="Aa!9"+secrets.token_hex(20)

SOCKET=["-w","-h","/var/run/postgresql","-U","postgres"]
ENV={k:v for k,v in os.environ.items() if k.upper() in {"PATH","PATHEXT","SYSTEMROOT","WINDIR","COMSPEC","TEMP","TMP","SYSTEMDRIVE","PROGRAMFILES","PROGRAMFILES(X86)","PROCESSOR_ARCHITECTURE","NUMBER_OF_PROCESSORS"}}
report={"sources":REVS,"image":IMAGE,"owner":N,"started":datetime.now(timezone.utc).isoformat(),"steps":[],"passed":False}
report["harness_sha256"]=hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
def save():
    (ROOT/(N+".json")).write_text(json.dumps(report,indent=2)+"\n")
def mark(stage):
    report["stage"]=stage;save();print(stage,flush=True)
def need(condition,what):
    if not condition:raise RuntimeError(what)
def sha(data):return hashlib.sha256(data).hexdigest()
def docker(*args,data=None,secret=False):
    env=dict(os.environ)
    if secret:env["POSTGRES_PASSWORD"]=PWD
    p=subprocess.run(["docker",*args],env=env,input=data,capture_output=True,timeout=400)
    if p.returncode:
        errors=p.stderr.decode(errors="replace")
        indicators=[s for s in ("already exists","not found","does not exist","permission denied","port is already allocated","connection refused","is starting up","not running","unhealthy","syntax error","violates","invalid input syntax","timeout","unknown flag","not ready","database system is starting up","No such","cannot be cast","ambiguous","authentication failed") if s.lower() in errors.lower()]
        raise RuntimeError("docker "+args[0]+" exit "+str(p.returncode)+" "+",".join(indicators))
    return p.stdout
def txt(*args,**kw):return docker(*args,**kw).decode().strip()
def owned():
    return txt("ps","-a","--no-trunc","--filter","label="+LABEL,"--format","{{.ID}} {{.Names}}").splitlines()
def volumes():
    return txt("volume","ls","--filter","label="+LABEL,"--format","{{.Name}}").splitlines()
def remove_containers():
    for row in owned():
        cid,name=row.split()
        need(name in [N+"-original",N+"-recovery"] and re.fullmatch("[0-9a-f]{64}",cid),"cleanup ownership")
        try:docker("stop","--time","20",cid)
        finally:docker("rm","-f","-v",cid)
def cleanup():
    remove_containers()
    for vol in volumes():
        need(vol in [N+"-original-data",N+"-recovery-data"],"volume ownership")
        docker("volume","rm",vol)
    networks=txt("network","ls","--filter","label="+LABEL,"--format","{{.Name}}").splitlines()
    for network in networks:
        need(network==N,"network ownership")
        docker("network","rm",N)
    need(not owned() and not volumes() and not txt("network","ls","--filter","label="+LABEL,"--format","{{.Name}}"),"cleanup incomplete")
def sql(cid,db,statement):
    need(db in DBS+("postgres",),"unexpected database")
    return txt("exec","-i","--user","postgres",cid,"psql",*SOCKET,"-XqAt","-v","ON_ERROR_STOP=1","-d",db,data=(statement+"\n").encode())
def start(tag,port=None):
    name=N+"-"+tag;vol=name+"-data"
    docker("volume","create","--label",LABEL,vol)
    need(vol in volumes(),"missing owned volume")
    # Let Docker assign a loopback-only port initially. Rebind that port after the
    # owned original stops so restored synthetic dedicated-tenant DSNs remain valid.
    publish="127.0.0.1:"+(port or "")+":5432"
    cid=txt("run","--pull=never","--detach","--name",name,"--label",LABEL,"--network",N,
        "--publish",publish,"--mount","type=volume,source="+vol+",target=/var/lib/postgresql",
        "--env","POSTGRES_PASSWORD","--env","POSTGRES_INITDB_ARGS=--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted",
        IMAGE,secret=True)
    need(cid+" "+name in owned(),"container ownership")
    addr=txt("port",cid,"5432/tcp")
    need(re.fullmatch(r"127\.0\.0\.1:\d+",addr),"non-loopback or ambiguous port")
    bind=addr.split(":")[1]
    need(not port or bind==port,"recovery port mismatch")
    docker("exec",cid,"sh","-ec",'for n in $(seq 1 300); do if [ "$(cat /proc/1/comm)" = postgres ] && pg_isready -q -U postgres; then exit 0; fi; sleep 1; done; exit 1')
    need(sql(cid,"postgres","SHOW server_version_num;")=="180007","PostgreSQL version")
    for db in DBS:sql(cid,"postgres","CREATE DATABASE "+db+";")
    return cid,bind
def dsn(port,db):
    return f"Host=127.0.0.1;Port={port};Database={db};Username=postgres;Password={PWD};SSL Mode=Disable;Pooling=false;Timeout=60;Command Timeout=180"
def migrate(slot,port,*args):
    mark(slot+" "+" ".join(args))
    base=WORK/slot if slot=="old" else CANDIDATE
    if slot=="old":need((base/".source").read_text()==REVS[slot],"source mismatch")
    dll=base/"src/Host/GhaylStack.DbMigrator/bin/Release/net11.0/GhaylStack.DbMigrator.dll"
    need(dll.is_file(),"missing migrator")
    if slot=="followup":need(sha(dll.read_bytes())==json.loads((ROOT/"binding.json").read_text())["migrator_sha256"],"candidate changed")
    home=WORK/N/"home";home.mkdir(parents=True,exist_ok=True)
    env=dict(ENV,HOME=str(home),USERPROFILE=str(home),APPDATA=str(home),LOCALAPPDATA=str(home),DOTNET_CLI_HOME=str(home),
        DOTNET_PROCESSOR_COUNT="2",DOTNET_ENVIRONMENT="Development",DOTNET_CLI_TELEMETRY_OPTOUT="1",
        DatabaseOptions__Provider="POSTGRESQL",DatabaseOptions__ConnectionString=dsn(port,"shared"),
        DatabaseOptions__MigrationsAssembly="GhaylStack.Migrations.PostgreSQL",
        JwtOptions__SigningKey=secrets.token_hex(48),Seed__DefaultAdminPassword=APP_PWD,Seed__DemoPassword=APP_PWD,
        Logging__LogLevel__Default="Warning",Logging__LogLevel__Microsoft="Warning",
        HTTP_PROXY="http://127.0.0.1:1",HTTPS_PROXY="http://127.0.0.1:1",NO_PROXY="127.0.0.1,localhost",
        AWS_EC2_METADATA_DISABLED="true")
    p=subprocess.run(["dotnet",str(dll),*args],cwd=dll.parent,env=env,capture_output=True,timeout=1100)
    log=(p.stdout+p.stderr).decode(errors="replace")
    entry={"revision":slot,"args":args,"exit":p.returncode,"assembly_sha256":sha(dll.read_bytes()),
           "catalog_pending":re.findall(r"\[tenant-catalog\] (?:applying )?(\d+) (?:pending )?migration",log),
           "tenants_seen":sorted(set(re.findall(r"\[(root|acme|globex|isolated)\] (?:migrating|seeding|migrations)",log))),
           "finished":"[migrator] finished successfully." in log}
    if p.returncode or not entry["finished"]:
        entry["exception_types"]=sorted(set(re.findall(r"\b[A-Za-z0-9.]{1,90}Exception\b",log)))[:18]
        entry["sqlstates"]=sorted(set(re.findall(r"\b([0-9A-Z]{5}): ",log)))[:10]
        entry["indicators"]=[x for x in ("SigningKey","DefaultAdminPassword","DemoPassword","ConnectionString","Validation failed","Redis","timeout","permission denied","does not exist","duplicate key","password authentication failed","No such host","Unable to resolve","not configured","configuration file","framework","InvalidOperation","Hangfire","Connection refused") if x.lower() in log.lower()]
        entry["frames"]=re.findall(r"\bat ([A-Za-z0-9_.]{1,160})\(",log)[:12]
    report["steps"].append(entry);save()
    need(entry["exit"]==0 and entry["finished"],"migrator failed")
    if args in (("apply",),("list-pending",)):
        need(entry["tenants_seen"]==["acme","globex","isolated","root"],"incomplete tenant traversal")
    if args==("list-pending",):
        need(entry["catalog_pending"]==["0"],"pending catalog change")
def snapshot(cid,db):
    dump=docker("exec","--user","postgres",cid,"pg_dump",*SOCKET,"--schema-only","--no-owner","--no-acl","-d",db)
    ddl=sha(b"\n".join(l for l in dump.splitlines() if not l.startswith((b"\\restrict ",b"\\unrestrict "))))
    # Full per-table canonical row multisets stay in memory. Evidence contains counts
    # and boolean comparisons only, never credentials, user identifiers or grants.
    raw=sql(cid,db,r"""BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT format('SELECT json_build_object(''table'', %L, ''rows'', coalesce(json_agg(to_jsonb(r)), ''[]''::json))::text FROM %I.%I r',schemaname||'.'||tablename,schemaname,tablename)
FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1
\gexec
COMMIT;""")
    data={};counts={};tenants={}
    for line in raw.splitlines():
        obj=json.loads(line,parse_float=Decimal);table=obj["table"];rows=obj["rows"]
        counts[table]=len(rows)
        data[table]=sha(json.dumps(sorted(json.dumps(row,sort_keys=True,default=str) for row in rows)).encode())
        if table in ("identity.Users","identity.Roles","identity.Groups","identity.RoleClaims","identity.GroupRoles","identity.UserRoles","identity.UserGroups"):
            tenants[table]={t:sum(r.get("TenantId")==t for r in rows) for t in ("root","acme","globex","isolated")}
            need(sum(tenants[table].values())==len(rows),"unexpected tenant")
    need("public.__EFMigrationsHistory" in counts and len(tenants)==7,"missing history or Identity tables")
    expected={"root","acme","globex"} if db=="shared" else {"isolated"}
    need({t for t,n in tenants["identity.Users"].items() if n}==expected,"user isolation mismatch")
    need({t for t,n in tenants["identity.Roles"].items() if n}==expected,"role isolation mismatch")
    if db=="shared":
        need(all(counts["identity."+t]>0 for t in ("Groups","RoleClaims","GroupRoles","UserRoles","UserGroups")),"empty membership fixture")
    sequences=sql(cid,db,r"""SELECT format('SELECT %L,last_value,is_called FROM %I.%I',schemaname||'.'||sequencename,schemaname,sequencename)
FROM pg_sequences WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1
\gexec""")
    return ({"schema_sha256":ddl,"table_count":len(data),"sequence_count":len(sequences.splitlines()),"sequence_state_sha256":sha(sequences.encode()),"migration_count":counts["public.__EFMigrationsHistory"],"identity_counts":tenants},data)
def compare(cid,before,name):
    mark(name)
    report[name]={}
    for db in DBS:
        meta,rows=snapshot(cid,db)
        changed=sorted(t for t in rows.keys()|before[db][1].keys() if rows.get(t)!=before[db][1].get(t))
        report[name][db]={"schema_counts_and_isolation_equal":meta==before[db][0],"all_row_multisets_equal":not changed,"changed_tables":changed}
        save()
        need(meta==before[db][0] and not changed,"database drift")
