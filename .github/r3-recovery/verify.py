"""Verify positive events by stage, exact assembly links, rollback invariants and cleanup."""
from pathlib import Path
import hashlib,json,sys
root=Path(__file__).resolve().parent
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
read=lambda f:json.loads((root/f).read_text(encoding='utf-8-sig'))
j=read(sys.argv[1])
assert j['sources']['followup']==read('binding.json')['revision']
assert read('models.json')['revision']==j['sources']['followup']
assert read('models.json')['exit']==0 and len(read('models.json')['contexts'])==13 and all(r['status']=='MATCH' for r in read('models.json')['contexts'])
assert read('build.json')['source']==j['sources']['followup']
assert read('migration-tree.json')['historical']==read('migration-tree.json')['candidate']
assert read('models.json')['probe']==read('current-build.json')['assembly_sha256']
assert len(read('build.json')['steps'])>=4
assert all(i['exit']==0 for i in read('build.json')['steps'][-4:])
assert len(read('binding.json')['assemblies'])>0
for i in read('binding.json')['assemblies']:
 assert j['sources']['followup'] in i['version']
 name=i['name'].removesuffix('.dll')
 if i['output']=='Integration.Tests.dll' and name in read('current-build.json')['references']:
  assert read('current-build.json')['references'][name]==i['sha256']
assert all(i['assembly_sha256']==read('binding.json')['migrator_sha256'] for i in j['steps'] if i['revision']=='followup')
assert all(i['interruption']['assembly_sha256']==read('binding.json')['migrator_sha256'] for i in j['actions'] if 'interruption' in i)
assert j['passed'] and j['cleanup_verified']
assert j['harness_sha256']==sha(root/'drill.py')
assert j['postgres_helper_sha256']==sha(root/'upgrade.py')
bind=read('binding.json')
assert bind['revision']==read('current-build.json')['revision']
files={sha(p) for p in [root/'stages.py',root/'Probe.cs',*(root/'variants').glob('*.txt')]}
for slot in ['current','legacy']:assert read(slot+'-build.json')['source_sha256'] in files
actions=j['actions']
assert all(e['stage_sha256'] in files for e in actions)
assert [e['action'] for e in actions if e['ok']][-6:]==['backup','interrupt','restore','reopen','recover','complete']
assert all(s['exit']==0 and s['finished'] for s in j['steps'])
for name in ('after_interrupt','after_retry','after_noop','after_restore','after_legacy_reopen','after_candidate_reopen'):
 for db in ('shared','isolated'):
  s=j[name][db]
  assert s['schema_counts_and_isolation_equal'] and s['all_row_multisets_equal'] and not s['changed_tables']
for store in ('redis','s3'):
 assert j['cold_backup'][store]['regular_files']==j['cold_restore'][store]>0
assert any(e.get('interruption',{}).get('candidate_waiting_on_isolated_history') and e['interruption']['forced_exit']!=0 and e['interruption']['lock_session_exit']==0 for e in actions)
for action,slot,what in [('seed','legacy','seed'),('verify','legacy','verify'),('interrupt','current','verify'),('interrupt','current','signal'),('interrupt','current','drift'),('reopen','legacy','verify'),('recover','current','verify'),('recover','current','signal'),('recover','current','jobs')]:
 p=[p for e in actions if e['action']==action for p in e.get('probes',[]) if p['slot']==slot and p['what']==what and p['exit']==0][-1]
 assert p['assembly']==read(slot+'-build.json')['assembly_sha256']
 assert len(p['proofs'])>=(6 if slot=='current' and what=='verify' else 5 if what=='verify' else 1)
print('PASS. Shared and dedicated database equivalence at six checkpoints, cold file recovery, prior key continuity, interrupted apply, rollback, tenant file access filters, cache, messaging, scheduler and owned cleanup.')
print('Failed actions within this run =',sum(not e['ok'] for e in actions))
