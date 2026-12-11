"""Drive only the fresh coordinator launched by this invocation."""
from pathlib import Path
import json,sys,subprocess,time,re
root=Path(__file__).resolve().parent
def py(*a):return [sys.executable,'-B',*a]
subprocess.run(py('independent.py','--pre'),cwd=root,check=True)
existing=set(root.glob('r3g05-*.json'))
child=subprocess.Popen(py('drill.py'),cwd=root)
while child.poll() is None:
 files=set(root.glob('r3g05-*.json'))-existing
 if files:
  assert len(files)==1
  receipt=files.pop()
  try:j=json.loads(receipt.read_text())
  except json.JSONDecodeError:time.sleep(.5);continue
  assert j['owner']==receipt.stem and re.fullmatch('r3g05-[0-9a-f]{18}',receipt.stem)
  print(receipt.stem,flush=True)
  result=subprocess.run(py('advance.py',receipt.stem,*'+stores +seed +verify +backup +interrupt +restore +reopen +recover +complete'.split()),cwd=root)
  print('advance exit',result.returncode,flush=True)
  break
 time.sleep(1)
sys.exit(child.wait())
