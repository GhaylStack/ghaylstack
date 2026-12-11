"""Build a private, silent simulator media bundle from explicit safe paths."""
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import struct
from subprocess import check_output
import sys
from tarfile import open as taropen

platform = sys.argv[1]
private, archive = map(Path, sys.argv[2:])
assert platform in {"ios", "android"}
assert private.is_dir() and not private.is_symlink()
metadata = json.loads((private / "events.json").read_text())
events = metadata["recorded"]
labels = {
    "ios-signed-out-launch": ("Unsigned iOS Simulator build. Organization sign-in.", "نسخة غير موقعة في محاكي iOS. تسجيل دخول المؤسسة."),
    "ios-signed-out-relaunch": ("The simulator app reopened at sign-in.", "أُعيد فتح التطبيق في المحاكي على شاشة تسجيل الدخول."),
    "workspace": ("Android Emulator. Signed in to a disposable backend before recording.", "محاكي أندرويد. اكتمل تسجيل الدخول إلى خادم تجريبي قبل التصوير."),
    "arabic-dark-preferences": ("Arabic preferences and dark theme.", "التفضيلات بالعربية والمظهر الداكن."),
    "foreground-session-restored": ("Returned to the app with the test session restored.", "عادت الجلسة التجريبية بعد استئناف التطبيق."),
    "signed-out-organization-picker": ("Returned to the organization sign-in screen.", "عودة إلى شاشة تسجيل دخول المؤسسة."),
}
expected = ["ios-signed-out-launch", "ios-signed-out-relaunch"] if platform == "ios" else [
    "workspace", "arabic-dark-preferences", "foreground-session-restored", "signed-out-organization-picker"]
assert [e["stage"] for e in events] == expected
assert all(set(e) == {"stage","elapsed"} for e in events)
starts = [float(e["elapsed"]) for e in events]
assert starts == sorted(set(starts)) and starts[0] >= 0
video = private/"journey.mp4"
assert video.is_file() and not video.is_symlink() and video.stat().st_size > 5000
codec = json.loads(check_output(["ffprobe","-v","error","-show_streams","-show_format","-of","json",video], text=True))
assert [s["codec_type"] for s in codec["streams"]] == ["video"]
length = float(codec["format"]["duration"])
assert 3 < length < 150 and starts[-1] < length


def at(seconds):
    ticks = int(seconds*1000)
    h, rem = divmod(ticks, 3600000)
    minutes, rem = divmod(rem, 60000)
    s, ms = divmod(rem, 1000)
    return f"{h:02}:{minutes:02}:{s:02}.{ms:03}"


for lang, index in ("en",0), ("ar",1):
    cues=[]
    for i, e in enumerate(events):
        start = starts[i]
        end = starts[i+1] if i+1 < len(starts) else length
        cues.append(f"{at(start)} --> {at(end)}\n{labels[e['stage']][index]}")
    (private/f"captions-{lang}.vtt").write_text("WEBVTT\n\n"+"\n\n".join(cues)+"\n",encoding="utf-8")

names = ["login.png", "journey.mp4", "events.json", "captions-en.vtt", "captions-ar.vtt"]
if platform == "ios":
    names.append("relaunch.png")
for name in names:
    p=private/name
    assert p.is_file() and not p.is_symlink()
    if p.suffix==".png":
        with p.open("rb") as f:
            b = f.read(24)
        assert b.startswith(b'\x89PNG\r\n\x1a\n') and min(struct.unpack('>II',b[16:24])) >= 300

source, qa = os.environ["PRODUCT_SOURCE"], os.environ["GITHUB_SHA"]
assert re.fullmatch("[0-9a-f]{40}",source) and re.fullmatch("[0-9a-f]{40}",qa)
result = {"productSource":source,"captureQaCommit":qa,"runnerId":os.environ["GITHUB_RUN_ID"],
          "runnerAttempt":os.environ["GITHUB_RUN_ATTEMPT"],"platform":metadata["platform"],"device":metadata["device"],
          "os":metadata["os"],"silent":True,"durationSeconds":length,"encodedDimensions":[codec["streams"][0]["width"],codec["streams"][0]["height"]],
          "scope":"Synthetic simulator media for local human review. Physical device, native speech and offline reconnect not tested.",
          "sha256":{n:sha256((private/n).read_bytes()).hexdigest() for n in names}}
(private/"provenance.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
with taropen(archive,"w:gz") as out:
    for name in [*names,"provenance.json"]:
        out.add(private/name,arcname=name,recursive=False)
