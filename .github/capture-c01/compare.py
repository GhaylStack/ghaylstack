"""Matched synthetic CLI rehearsals in one disposable native Linux runner."""
from contextlib import redirect_stdout
from datetime import datetime, timezone
from hashlib import sha256
from pathlib import Path
import json
import os
import re
import secrets
import signal
import ssl
import subprocess
import sys
import time
from urllib.request import urlopen
from xml.etree import ElementTree as ET
from zipfile import ZipFile

script = Path(__file__).resolve().parent
sys.path.insert(0,str(script.parent/'scripts'))
import native_linux as runtime

root, candidate_feed, pw = map(Path,sys.argv[1:4])
base_config = json.loads((script/'baseline-packages.json').read_text())
final_source = os.environ['PRODUCT_SOURCE']
baseline_source = 'c8b4c31e7d06aa97d5cd678dcf9ffc72e8ff6918'
baseline_feed = root/'baseline-feed'
baseline_feed.mkdir()
for item in base_config:
    name = f"{item['name']}.{item['version']}.nupkg"
    with urlopen(item['url'],timeout=30) as response:
        payload=response.read(12*1024*1024)
    assert sha256(payload).hexdigest()==item['sha256'] and item['source']==baseline_source
    (baseline_feed/name).write_bytes(payload)


def ms():
    return int(time.monotonic()*1000)


def safe_doctor(log):
    txt=re.sub(r'\x1b\[[0-?]*[ -/]*[@-~]', '', log)
    checks=[]
    for line in txt.splitlines():
        pieces=[s.strip() for s in line.split('│')]
        if len(pieces)>3 and pieces[2] in ('PASS','WARN','FAIL') and re.fullmatch(r'[A-Za-z0-9 ._/+()#-]{2,43}',pieces[1]):
            checks.append(f'{pieces[1]}  {pieces[2]}')
    return sorted(set(checks))


def episode(label, feed, version, source):
    private=root/label
    private.mkdir()
    work=private/'private-runtime'
    work.mkdir()
    gl=work/'bin/g'
    app=work/'Test App'
    install=work/'install'; install.mkdir()
    baseenv = dict(os.environ,DOTNET_CLI_HOME=str(work/'profile'))
    localenv = dict(baseenv, NUGET_PACKAGES=str(work/'packages'), NUGET_HTTP_CACHE_PATH=str(work/'http'))
    private_log=work/'runtime.log'
    packages={}
    for id in ('GhaylStack.CLI','GhaylStack.NET.StarterKit'):
        artifact=feed/f'{id}.{version}.nupkg'
        with ZipFile(artifact) as package:
            attributes=ET.fromstring(package.read(id+'.nuspec'))
            assert attributes.findtext('.//{*}id')==id and attributes.findtext('.//{*}version')==version
            assert attributes.find('.//{*}repository').get('commit')==source
        packages[artifact.name]=sha256(artifact.read_bytes()).hexdigest()
    feeds=ET.Element('configuration'); sources=ET.SubElement(feeds,'packageSources'); ET.SubElement(sources,'clear'); ET.SubElement(sources,'add',key='local',value=str(feed)); ET.ElementTree(feeds).write(install/'NuGet.Config')
    evidence={'source':source,'version':version,'packages':packages,'sameSyntheticName':'Trial.One',
             'knownHistoricalAuditCodesRetained':['NU1902','NU1903'] if label=='baseline' else [],
             'startedUtc':datetime.now(timezone.utc).isoformat(),'events':[]}

    def save():
        tmp=private/'status.tmp'; tmp.write_text(json.dumps(evidence,indent=2)+'\n',encoding='utf-8'); tmp.replace(private/'status.json')

    def event(message, start=None, status=None):
        row={'message':message}
        if status is not None: row['exit']=status
        if start is not None: row['durationSeconds']=(ms()-start)/1000
        evidence['events'].append(row); save()

    def command(args, display=None, *, cwd=install, env=localenv, expected=0):
        began=ms(); p=subprocess.run(args,cwd=cwd,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=900)
        with private_log.open('ab') as capture: capture.write(p.stdout)
        if display: event(display,began,p.returncode)
        if expected is None: assert p.returncode!=0
        elif p.returncode!=expected: raise RuntimeError('Onboarding command failed')
        return p

    save()
    viewer=None; launcher=None; current=None; label_id=None; active_volumes=set(); before=set()
    try:
        command(['dotnet','tool','install','GhaylStack.CLI','--version',version,'--configfile','NuGet.Config','--no-cache','--tool-path',gl.parent])
        template=feed/f'GhaylStack.NET.StarterKit.{version}.nupkg'
        command(['dotnet','new','install',template])
        command([gl,'--version'],f'$ g --version · {version}')
        doctor=command([gl,'doctor'],'$ g doctor')
        for check in safe_doctor(doctor.stdout.decode('utf-8',errors='replace')): event(check)
        command([gl,'new','Trial.One','-o',app,'--skip-install','--git','false','--non-interactive'],
                '$ g new Trial.One -o "Test App" --skip-install --git false --non-interactive')
        assert (app/'src/Host/Trial.One.AppHost').is_dir()
        for portal in ('admin','dashboard'):
            command(['npm','ci','--prefix','clients/'+portal],f'$ npm ci --prefix clients/{portal}',cwd=app,env=baseenv)
        crt=work/'localhost.crt'
        command(['dotnet','dev-certs','https','--export-path',crt,'--format','PEM'],cwd=app,env=baseenv)
        baseenv['NODE_EXTRA_CA_CERTS']=str(crt)
        tls=ssl.create_default_context(cafile=str(crt))
        current='r3c01-'+secrets.token_hex(5); label_id='ghayl.c01='+current
        active_volumes={current+'-'+name for name in runtime.VOLUMES}
        before=set(runtime.lines('ps','-aq','--no-trunc'))
        assert not any(map(runtime.listening,runtime.PORTS)) and active_volumes.isdisjoint(runtime.lines('volume','ls','-q'))
        for volume in active_volumes: runtime.docker('volume','create','--label',label_id,volume)
        baseenv.update(LocalResources__Prefix=current,LocalResources__Lifetime='Session',
                       DevelopmentTools__PgAdmin='false',DevelopmentTools__RedisInsight='false',DevelopmentTools__Mailpit='false')
        if label=='baseline':
            command([gl,'run','--dry-run'],'$ g run --dry-run · unavailable in v1.0.2',cwd=app,expected=None)
            command_line=['dotnet','run','--project','src/Host/Trial.One.AppHost/Trial.One.AppHost.csproj','--launch-profile','https']
            display='$ '+ ' '.join(command_line)
            baseenv['WarningsNotAsErrors']='NU1902;NU1903'
        else:
            command_line=[gl,'run',app]
            display='$ g run "Test App"'
        event(display)
        start=ms()
        with private_log.open('a',encoding='utf-8') as capture:
            launcher=subprocess.Popen(command_line,cwd=app,env=baseenv,start_new_session=True,stdout=capture,stderr=subprocess.STDOUT)
            with redirect_stdout(capture): runtime.ready(launcher,tls)
        ready_ms=ms()
        evidence['readySeconds']=(ready_ms-start)/1000
        evidence['apiReady']=True
        event('API readiness 200 · Admin and Dashboard sign-in pages 200',start)
        viewer=subprocess.Popen(['node',str(script/'record.cjs'),str(pw),str(private)],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
        deadline=time.monotonic()+120
        while not (private/'page-seen').exists():
            if viewer.poll() is not None or time.monotonic()>deadline:
                raise RuntimeError('Browser did not confirm the actual ready page')
            time.sleep(.5)
        stopped_at=ms()
        with private_log.open('a',encoding='utf-8') as capture:
            with redirect_stdout(capture): runtime.stop(launcher)
        event('Ctrl+C · app host exited',stopped_at,launcher.returncode)
        with private_log.open('a',encoding='utf-8') as capture:
            with redirect_stdout(capture): runtime.verify_shutdown(launcher.pid,app,before)
        owned=set(runtime.lines('volume','ls','-q','--filter','label='+label_id))
        for vol in active_volumes & owned: runtime.docker('volume','rm',vol)
        assert active_volumes.isdisjoint(runtime.lines('volume','ls','-q'))
        evidence.update(stopSeconds=(ms()-stopped_at)/1000, exited=launcher.returncode, appHoldSeconds=(stopped_at-ready_ms)/1000, cleanStop=True)
        event('Scoped processes, listeners, containers and test volumes cleared')
        (private/'capture-finish').touch()
        assert viewer.wait(timeout=60)==0
        evidence['renderedCapture']=True
        save()
    except (OSError,RuntimeError,AssertionError,subprocess.SubprocessError) as failure:
        evidence['failureClass']=type(failure).__name__
        evidence.setdefault('apiReady',False)
        # Only extract bounded compiler or audit diagnostic identifiers.
        if private_log.exists():
            evidence['diagnosticCodes']=sorted(set(re.findall(r'\b(?:NU|MSB|NETSDK|CS|CA)\d{3,5}\b',private_log.read_text(encoding='utf-8',errors='replace'))))[:40]
        event('This runtime did not complete the ready-page and stop sequence.')
        if viewer is None:
            (private/'capture-finish').touch()
            subprocess.run(['node',str(script/'record.cjs'),str(pw),str(private)],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=60,check=False)
        print(label,'incomplete',type(failure).__name__,evidence.get('diagnosticCodes',[]),flush=True)
    finally:
        if launcher is not None and launcher.poll() is None:
            runtime.stop(launcher)
        if launcher is not None:
            with private_log.open('a',encoding='utf-8') as capture:
                with redirect_stdout(capture): runtime.verify_shutdown(launcher.pid,app,before)
        if label_id:
            owned=set(runtime.lines('volume','ls','-q','--filter','label='+label_id))
            for vol in active_volumes & owned: runtime.docker('volume','rm',vol)
        if viewer is not None and viewer.poll() is None:
            viewer.terminate(); viewer.wait(timeout=20)
    return evidence

signal.signal(signal.SIGTERM, lambda *_: sys.exit(143))
results={label:episode(label,feed,version,revision) for label,feed,version,revision in [
    ('baseline',baseline_feed,'1.0.2',baseline_source),('final',candidate_feed,'1.1.0',final_source)]}
(root/'comparison.json').write_text(json.dumps({'run':os.environ['GITHUB_RUN_ID'],'qaCommit':os.environ['GITHUB_SHA'],
    'runner':'same standard GitHub ubuntu-24.04 Linux x86_64 runner, sequential cold project installs',
    'comparability':'Both versions use Trial.One, the same loopback ports, browser, login view and viewport. Sequential shared image and tool caches can affect durations. The legacy published CLI has no g run command.',
    'results':results},indent=2)+'\n',encoding='utf-8')
