def vol(k,side):return N+'-'+k+'-'+side+'-data'
def helper(v,script,data=None,ro=False):
    need(v in owned(['volume','ls'],'{{.Name}}'),'volume not owned')
    return docker('run','--rm','-i','--pull=never','--network','none','--mount','type=volume,source='+v+',target=/backup'+(',readonly' if ro else ''),'--entrypoint','sh',u.IMAGE,'-ec','cd /backup && '+script,data=data)
def archive(v):
    a=helper(v,'tar -cf - .',ro=True)
    hashes={}
    with tarfile.open(fileobj=io.BytesIO(a)) as t:
        for f in t:
            need(not f.name.startswith('/') and '..' not in f.name.split('/') and (f.isfile() or f.isdir()),'unsafe archive')
            if f.isfile():hashes[f.name]=sha(t.extractfile(f).read())
    need(hashes,'empty archive')
    return a,hashes
def start_stores(side,restore=False):
    ports=state.setdefault('ports',{})
    for k,image in images.items():
        v=vol(k,side)
        if v not in owned(['volume','ls'],'{{.Name}}'):
            need(txt('volume','create','--label',L,v)==v,'create volume')
            if k=='s3':helper(v,'chown 10001:10001 .')
        if restore:
            a,h=state['backups'][k]
            helper(v,'tar -xpf -',a)
            need(archive(v)[1]==h,'cold file mismatch')
            report.setdefault('cold_restore',{})[k]=len(h)
        cp='6379' if k=='redis' else '9000'
        args=['run','--pull=never','-d','--label',L,'--name',v[:-5],'--hostname','recovery-'+k,'--network',N,'--publish','127.0.0.1:'+ports.get(k,'')+':'+cp,'--mount','type=volume,source='+v+',target=/data']
        if k=='redis':
            expose=['VALKEYCLI_AUTH']
            tail=['--entrypoint','sh',image,'-ec','exec docker-entrypoint.sh valkey-server --requirepass "$VALKEYCLI_AUTH" --save "" --appendonly no']
        else:
            expose=['RUSTFS_ACCESS_KEY','RUSTFS_SECRET_KEY']
            tail=['--env','RUSTFS_VOLUMES=/data',image]
        cid=d(*args,*sum((['--env',e] for e in expose),[]),*tail,expose=expose).decode().strip()
        need(cid+' '+v[:-5] in owned(['ps','-a','--no-trunc'],'{{.ID}} {{.Names}}'),'store ownership')
        state['stores'][k]=cid
        addr=txt('port',cid,cp+'/tcp')
        need(re.fullmatch(r'127\.0\.0\.1:\d+',addr),'loopback')
        need(ports.setdefault(k,addr.split(':')[1])==addr.split(':')[1],'port changed')
        for _ in range(100):
            need(txt('inspect','--format','{{.State.Running}}',cid)=='true',k+' stopped')
            try:
                if k=='redis' and txt('exec',cid,'valkey-cli','ping')=='PONG':break
                if k=='s3':
                    with urllib.request.build_opener(urllib.request.ProxyHandler({})).open('http://'+addr+'/health',timeout=4) as r:
                        if r.status==200:break
            except Exception:pass
            time.sleep(1)
        else:raise RuntimeError(k+' readiness')
def envbase():
    home=u.WORK/N/'home'
    return dict(u.ENV,HOME=str(home),USERPROFILE=str(home),APPDATA=str(home),LOCALAPPDATA=str(home),DOTNET_CLI_HOME=str(home),DOTNET_PROCESSOR_COUNT='2',DOTNET_CLI_TELEMETRY_OPTOUT='1',AWS_EC2_METADATA_DISABLED='true',HTTP_PROXY='http://127.0.0.1:1',HTTPS_PROXY='http://127.0.0.1:1',NO_PROXY='127.0.0.1,localhost')
def probe(slot,what):
    mark(slot+' '+what)
    cwd=u.WORK/'integrated-probe'/slot/'run'
    b=json.loads((ROOT/(slot+'-build.json')).read_text())
    deps=b['runtime_deps']
    need(sha((cwd/'RecoveryProbe.dll').read_bytes())==b['assembly_sha256'],'build binding')
    env=dict(envbase(),MASTER=creds['PROBE_MASTER'],REDIS='127.0.0.1:'+state['ports']['redis']+',password='+creds['VALKEYCLI_AUTH']+',ssl=false,connectTimeout=25000,syncTimeout=25000',DATABASE=u.dsn(state['port'],'shared'),ENDPOINT='http://127.0.0.1:'+state['ports']['s3'],ACCESS=creds['RUSTFS_ACCESS_KEY'],SECRET=creds['RUSTFS_SECRET_KEY'])
    p=subprocess.run(['dotnet','exec','--depsfile',deps+'.deps.json','--runtimeconfig',deps+'.runtimeconfig.json','RecoveryProbe.dll',what],cwd=cwd,env=env,capture_output=True,timeout=540)
    lines=(p.stdout+p.stderr).decode(errors='replace').splitlines()
    proofs=[l[6:] for l in lines if re.fullmatch('PROOF [a-z-]+',l)]
    item=dict(slot=slot,what=what,exit=p.returncode,assembly=b['assembly_sha256'],proofs=proofs,diagnostics=[l for l in lines if re.fullmatch(r'(FAIL|FRAME) [\w <>.$-]{1,120}',l)])
    report['actions'][-1].setdefault('probes',[]).append(item);save()
    need(p.returncode==0 and len(proofs)>=(5 if what=='verify' else 1),'probe failed')
def dispatch(action):
    phase=state['phase']
    if action in ('stores','resetstores'):
        need(phase in ('legacy','stores'),'unexpected phase')
        remove_stores();start_stores('original');state['phase']='stores'
    elif action=='seed':
        need(phase in ('stores','seed'),'expected stores');probe('legacy','seed');state['phase']='seed'
    elif action=='verify':
        need(phase in ('seed','verify'),'expected seed');probe('legacy','verify');state['phase']='verify'
    else:later(action,phase)
def backup():
    cid=state['cid']
    for db,tenant in [('shared','acme'),('isolated','isolated')]:
        n=sql(cid,db,'''WITH inserted AS (
INSERT INTO files."FileAssets" ("Id","OwnerType","FileName","OriginalFileName","ContentType","SizeBytes","StorageKey","Visibility","Status","ScanStatus","CreatedByUserId","CreatedAtUtc","IsDeleted","TenantId")
SELECT gen_random_uuid(),'RecoveryFixture','sample.txt','sample.txt','text/plain',64,'private/{0}/sample.txt',1,1,0,"Id"::text,now(),false,'{0}' FROM identity."Users"
WHERE "TenantId"='{0}' AND NOT EXISTS (SELECT 1 FROM files."FileAssets" WHERE "StorageKey"='private/{0}/sample.txt') LIMIT 1 RETURNING 1)
SELECT count(*) FROM inserted;'''.format(tenant))
        need(n in ('0','1'),'metadata insert')
    before={db:snapshot(cid,db) for db in u.DBS}
    report['before']={db:s[0] for db,s in before.items()}
    state['before']=before
    for db in u.DBS:
        state['backups'][db]=docker('exec','--user','postgres',cid,'pg_dump',*u.SOCKET,'--format=custom','-d',db)
    report['dump_bytes']={db:len(state['backups'][db]) for db in u.DBS}
    need(txt('exec',state['stores']['redis'],'valkey-cli','SAVE')=='OK','SAVE')
    for c in state['stores'].values():docker('stop','--time','60',c)
    for k in images:
        a,h=archive(vol(k,'original'))
        need(k!='redis' or any(f.endswith('dump.rdb') for f in h),'missing rdb')
        state['backups'][k]=(a,h)
        report.setdefault('cold_backup',{})[k]={'bytes':len(a),'regular_files':len(h)}
    state['phase']='cold'
    remove_stores();start_stores('original')
    state['phase']='backup'
def interrupt():
    cid=state['cid'];port=state['port']
    psql=subprocess.Popen(['docker','exec','-i','--user','postgres',cid,'psql',*u.SOCKET,'-XqAt','-v','ON_ERROR_STOP=1','-d','isolated'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
    proc=None
    check="""select count(*) from pg_locks where relation='public."__EFMigrationsHistory"'::regclass and database=(select oid from pg_database where datname='isolated') and """
    rec=report['actions'][-1].setdefault('interruption',{})
    try:
        psql.stdin.write(b'BEGIN; SET LOCAL idle_in_transaction_session_timeout = 600000; LOCK TABLE public."__EFMigrationsHistory" IN ACCESS EXCLUSIVE MODE;\n')
        psql.stdin.flush()
        for _ in range(15):
            if sql(cid,'isolated',check+"granted and mode='AccessExclusiveLock';")=='1':break
            time.sleep(1)
        else:raise RuntimeError('unable to acquire controlled fixture lock')
        dll=u.CANDIDATE/'src/Host/GhaylStack.DbMigrator/bin/Release/net11.0/GhaylStack.DbMigrator.dll'
        rec['assembly_sha256']=sha(dll.read_bytes())
        env=dict(envbase(),DOTNET_ENVIRONMENT='Development',DatabaseOptions__Provider='POSTGRESQL',DatabaseOptions__ConnectionString=u.dsn(port,'shared'),DatabaseOptions__MigrationsAssembly='GhaylStack.Migrations.PostgreSQL',JwtOptions__SigningKey=secrets.token_hex(48),Seed__DefaultAdminPassword=u.APP_PWD,Seed__DemoPassword=u.APP_PWD,Logging__LogLevel__Default='Warning',Logging__LogLevel__Microsoft='Warning')
        proc=subprocess.Popen(['dotnet',str(dll),'apply'],cwd=dll.parent,env=env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        for _ in range(150):
            need(proc.poll() is None,'candidate exited before interruption')
            if sql(cid,'isolated',check+"not granted and pid in (select pid from pg_stat_activity where wait_event_type='Lock');")!='0':break
            time.sleep(1)
        else:raise RuntimeError('no candidate waiting on isolated history')
        rec['candidate_waiting_on_isolated_history']=True
        need(proc.poll() is None,'not running')
        # The fixture intentionally simulates a process crash while this child waits for its database lock.
        proc.kill()
        rec['forced_exit']=proc.wait(timeout=35)
        need(rec['forced_exit']!=0,'expected interruption')
    finally:
        try:
            if proc and proc.poll() is None:
                proc.kill()
                proc.wait(timeout=35)
        finally:
            psql.communicate(b'ROLLBACK;\n',timeout=40)
            rec['lock_session_exit']=psql.returncode
    need(psql.returncode==0,'lock release')
def later(action,phase):
    cid=state['cid'];port=state['port']
    if action=='backup':
        if phase=='cold':
            remove_stores();start_stores('original');state['phase']='backup';return
        need(phase=='verify','expected verified fixture');backup()
    elif action=='interrupt':
        need(phase in ('backup','interrupted','applied','ready-drift'),'expected backup')
        if phase=='backup':
            migrate('followup',port,'list-pending')
            mark('controlled interruption')
            interrupt();state['phase']='interrupted'
        if state['phase']=='interrupted':
            compare(cid,state['before'],'after_interrupt')
            for name in ['after_retry','after_noop']:
                migrate('followup',port,'apply');compare(cid,state['before'],name)
            state['phase']='applied'
        if state['phase']=='applied':
            probe('current','verify');probe('current','signal')
            state['phase']='ready-drift'
        probe('current','drift');state['phase']='drift'
    elif action=='restore':
        need(phase in ('drift','pg-restored'),'expected drift')
        remove_stores()
        if phase=='drift':
            u.remove_containers()
            cid,port=u.start('recovery',port);state.update(cid=cid,port=port)
            for db in u.DBS:docker('exec','-i','--user','postgres',cid,'pg_restore',*u.SOCKET,'--exit-on-error','--single-transaction','-d',db,data=state['backups'][db])
            compare(cid,state['before'],'after_restore');state['phase']='pg-restored'
        start_stores('recovery',True);state['phase']='restore'
    elif action=='reopen':
        need(phase=='restore','expected restore')
        migrate('old',port,'apply');compare(cid,state['before'],'after_legacy_reopen')
        probe('legacy','verify');state['phase']='reopen'
    elif action=='recover':
        need(phase in ('reopen','workers'),'expected reopened')
        if phase=='reopen':
            migrate('followup',port,'apply');compare(cid,state['before'],'after_candidate_reopen')
            probe('current','verify');probe('current','signal');state['phase']='workers'
        probe('current','jobs');state['phase']='recover'
    elif action=='complete':
        need(phase=='recover','incomplete')
        state['backups'].clear();report['passed']=True;state['phase']='complete'
    else:raise RuntimeError('stage')
