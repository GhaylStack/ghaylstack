"""Run only on two disposable public checkouts. Never publish the adapter build."""
from pathlib import Path
import hashlib, json, os, re, shutil, subprocess, sys
from xml.etree import ElementTree as ET

KIT = Path(__file__).resolve().parent
CONTRACTS = KIT/'contracts.json'
INFO = json.loads(CONTRACTS.read_text(encoding='utf-8'))
LIBRARIES = {('GhaylStack.' if x['project']=='Modules.Multitenancy' else 'GhaylStack.Framework.')+x['project']+'.dll'
             for x in INFO['contracts']}
FLAGS = ['-p:GhaylHistoricalHost=v1', '-p:CustomAfterMicrosoftCommonTargets='+str(KIT/'Bindings.targets')]
TESTS = {
    'Caching.Tests': ['CacheCompositionTests', 'HeroCachingRegistrationTests','HybridCacheBehaviorTests','ObservableHybridCacheTests'],
    'Framework.Tests': ['IndependentIntegrationOptionsTests','QuotaExtensionsTests','RealtimeWiringTests',
                        'S3PrefixValidationTests','S3PresignEndpointTests','S3StorageKeyLayoutTests',
                        'CorsConfigurationTests','CorsPolicyTests','ForwardedHeadersHostDefaultsTests',
                        'OptionsDefaultsTests','PlatformCompositionTests','PlatformProxyTrustTests',
                        'RedisKeyPrefixWiringTests','TrustedProxyOptionsBindingTests']
}

def check(ok, message):
    if not ok:
        raise ValueError(message)

def head(repo):
    return subprocess.check_output(['git','-C',repo,'rev-parse','HEAD'],text=True).strip()

def build(path, adapter=False):
    subprocess.run(['dotnet','build',str(path),'-c','Release','-warnaserror',*(FLAGS if adapter else [])],check=True)
    return path/'bin/Release/net11.0'

def shape(tool, path):
    return json.loads(subprocess.check_output(['dotnet',tool/'Inspect.dll',path,CONTRACTS]))

def verify(caller, replacement, pin):
    check(os.environ.get('GITHUB_ACTIONS') == 'true' and os.environ.get('GITHUB_REPOSITORY') == 'GhaylStack/ghaylstack','Use the isolated workflow')
    workspace=Path(os.environ['GITHUB_WORKSPACE']).resolve()
    check(caller==workspace/'caller' and replacement==workspace/'candidate','unexpected verification roots')
    check(head(caller)==INFO['input'] and re.fullmatch('[0-9a-f]{40}',pin) and head(replacement)==pin,'subject changed')
    for repo in (caller,replacement):
        check(not subprocess.check_output(['git','-C',repo,'status','--porcelain']),'checkout not clean')
    print('Historical input', head(caller), 'Candidate', pin, flush=True)
    tool=build(KIT/'inspect')
    source=build(caller/'src/Tests/Architecture.Tests')
    baseline=shape(tool,source)
    check(len(baseline)==29 and len(LIBRARIES)==7,'inventory size')
    subject=build(replacement/'src/Tests/Architecture.Tests',adapter=True)
    check(shape(tool,subject)==baseline,'host assembly signature drift')
    print('Verified adapter contracts',len(baseline),'assemblies',len(LIBRARIES),flush=True)
    for name,classes in TESTS.items():
        project=caller/'src/Tests'/name
        binaries=build(project)
        callers=binaries/(name+'.dll')
        prior=hashlib.sha256(callers.read_bytes()).hexdigest()
        count=0
        for assembly in sorted(LIBRARIES):
            current=binaries/assembly
            if not current.is_file():
                continue
            check(not current.is_symlink() and current.resolve().parent==binaries,'assembly path')
            shutil.copyfile(subject/assembly,current)
            count+=1
        check(count>0,'no framework dependencies')
        results=workspace/'evidence'/name
        subprocess.run(['dotnet','test',str(project),'--no-build','-c','Release',
                        '--filter','|'.join('FullyQualifiedName~'+item+'.' for item in classes),
                        '--logger','trx;LogFileName=binding.trx','--results-directory',str(results)],check=True)
        check(hashlib.sha256(callers.read_bytes()).hexdigest()==prior,'caller was recompiled')
        payload=(results/'binding.trx').read_bytes()
        rows=ET.fromstring(payload).findall('.//{*}UnitTestResult')
        check(rows and all(row.get('outcome')=='Passed' for row in rows),'incomplete caller replay')
        for item in classes:
            check(any(item+'.' in r.get('testName','') for r in rows),'missing suite '+item)
        print('Caller verified',name,len(rows),prior,hashlib.sha256(payload).hexdigest(),flush=True)

if __name__=='__main__':
    verify(Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve(),sys.argv[3])
