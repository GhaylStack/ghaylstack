"""Record a synthetic Android journey after leaving the credential form."""
from contextlib import contextmanager, suppress
import json
import os
import secrets
import subprocess
import time


@contextmanager
def capture_after_sign_in(shell, serial, private):
    old_mask = os.umask(0o077)
    adb = ["adb", "-s", serial]
    remote = f"/sdcard/ghayl-capture-{secrets.token_hex(5)}.mp4"
    output = private / "journey.mp4"
    recorder = None
    started = time.monotonic()
    marks = []

    def mark(stage):
        marks.append({"stage": stage, "elapsed": round(time.monotonic() - started, 3)})
        time.sleep(1.5)

    def stop():
        if recorder is None or recorder.poll() is not None:
            return
        pids = shell("pidof", "screenrecord").split()
        matching = [pid for pid in pids if pid.isdigit() and remote in shell("cat", f"/proc/{pid}/cmdline")]
        if len(matching) != 1:
            raise RuntimeError("The capture-owned Android screen recorder was not identified")
        shell("kill", "-INT", matching[0])
        recorder.wait(timeout=15)

    try:
        recorder = subprocess.Popen(
            [*adb,"shell","screenrecord","--size","720x1600","--bit-rate","4000000","--time-limit","140",remote],
            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        )
        time.sleep(2)
        if recorder.poll() is not None:
            raise RuntimeError("The Android screen recorder did not start")
        yield mark
        stop()
        subprocess.run([*adb,"pull",remote,str(output)], capture_output=True, check=True, timeout=30)
        if not output.is_file() or not output.stat().st_size:
            raise RuntimeError("Android capture file was empty")
        (private / "events.json").write_text(json.dumps({
            "platform":"Android Emulator", "device":"API 36 x86-64 KVM emulator", "os":"Android API 36", "recorded":marks,
        })+"\n", encoding="utf-8")
    finally:
        with suppress(OSError, RuntimeError, TimeoutError, subprocess.SubprocessError):
            stop()
        if recorder is not None and recorder.poll() is None:
            recorder.terminate()
        with suppress(OSError, RuntimeError, TimeoutError):
            shell("rm", "-f", remote)
        os.umask(old_mask)
