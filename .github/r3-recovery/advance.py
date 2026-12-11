"""Continue only the named isolated drill, stopping on any unsuccessful or unexpected step."""
import sys,json,time,re
from pathlib import Path
name,*actions=sys.argv[1:]
assert re.fullmatch('r3g05-[0-9a-f]{18}',name)
base=Path(__file__).resolve().parent
cmd=base/(name+'.cmd')
def read():
    while True:
        try:return json.loads((base/(name+'.json')).read_text())
        except json.JSONDecodeError:time.sleep(.5)
def wait(i,a):
    while True:
        j=read()
        if len(j['actions'])>i:
            item=j['actions'][i]
            assert item['action']==a
            if 'finished' in item:
                print(a,item['ok'],flush=True)
                assert item['ok']
                return
        assert 'finished' not in j
        time.sleep(3)
for a in actions:
    j=read()
    assert 'finished' not in j
    if a.startswith('+'):
        i=len(j['actions'])
        assert not i or 'finished' in j['actions'][-1]
        assert not cmd.exists()
        a=a[1:]
        tmp=cmd.with_suffix('.next')
        tmp.write_text(a,encoding='ascii')
        tmp.rename(cmd)
    else:i=len(j['actions'])-1 if j['actions'] and j['actions'][-1]['action']==a else len(j['actions'])
    wait(i,a)
