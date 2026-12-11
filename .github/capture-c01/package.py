"""Write an allowlisted C01 review archive and bilingual timed captions."""
from hashlib import sha256
from pathlib import Path
import json
import subprocess
import sys
from tarfile import open as taropen

root, archive = map(Path,sys.argv[1:])
summary=json.loads((root/'comparison.json').read_text())
labels={
    'measured-cli-actions':('Observed CLI commands in an isolated native Linux test.','أوامر الأداة الفعلية في اختبار لينكس معزول.'),
    'actual-ready-page':('The generated app returns its actual sign-in page.','يعرض التطبيق المُنشأ صفحة تسجيل الدخول الفعلية.'),
    'stop-receipt':('Observed shutdown and cleanup result.','نتيجة الإيقاف والتنظيف الفعليين.'),
}


def at(seconds):
    ticks=max(0,int(seconds*1000)); mins, ticks=divmod(ticks,60000); sec, millis=divmod(ticks,1000)
    return f'00:{mins:02}:{sec:02}.{millis:03}'


members=['comparison.json']
for label in ('baseline','final'):
    d=root/label
    video=d/'capture.webm'
    assert video.is_file() and not video.is_symlink() and video.stat().st_size
    markers=json.loads((d/'markers.json').read_text())
    media=json.loads(subprocess.check_output(['ffprobe','-v','error','-of','json','-show_streams','-show_format',video],text=True))
    assert [s['codec_type'] for s in media['streams']]==['video']
    duration=float(media['format']['duration']); assert 5 < duration < 150
    stages=markers['stages']; milestones=[row['elapsed'] for row in stages]
    assert milestones==sorted(set(milestones))
    # The browser starts recording after initialization. Use the checked stage ordering
    # and bound each cue to the recorded clip duration.
    starts=[0] + [min(float(x)-float(milestones[0]),duration-.4) for x in milestones[1:]]
    assert starts==sorted(set(starts)) and starts[-1]<duration
    for lang,index in [('en',0),('ar',1)]:
        cues=[]
        for i,row in enumerate(stages):
            end=starts[i+1] if i+1<len(stages) else duration
            cues.append(f'{at(starts[i])} --> {at(end)}\n{labels[row["stage"]][index]}')
        (d/f'captions-{lang}.vtt').write_text('WEBVTT\n\n'+'\n\n'.join(cues)+'\n',encoding='utf-8')
    names=['capture.webm','status.json','markers.json','captions-en.vtt','captions-ar.vtt']
    if (d/'ready.png').is_file(): names.append('ready.png')
    if summary['results'][label].get('renderedCapture'):
        assert 'ready.png' in names
    summary['results'][label]['captureDurationSeconds']=duration
    summary['results'][label]['browser']=markers['browser']
    summary['results'][label]['viewport']=markers['viewport']
    members.extend(f'{label}/{name}' for name in names)
(root/'comparison.json').write_text(json.dumps(summary,indent=2)+'\n',encoding='utf-8')
(root/'SHA256SUMS.txt').write_text(''.join(f'{sha256((root/name).read_bytes()).hexdigest()}  {name}\n' for name in members),encoding='utf-8')
with taropen(archive,'w:gz') as out:
    for name in [*members,'SHA256SUMS.txt']:
        p=root/name
        assert p.is_file() and not p.is_symlink()
        out.add(p,arcname=name,recursive=False)
