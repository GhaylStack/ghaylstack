import subprocess
import sys
import time
import xml.etree.ElementTree as ET
from pathlib import Path


def verify_config(main):
    namespace = "{http://schemas.android.com/apk/res/android}"
    app = ET.parse(main / "AndroidManifest.xml").getroot().find("application")
    assert app.get(namespace + "localeConfig") == "@xml/locales_config"
    assert app.get(namespace + "supportsRtl") == "true"
    config = ET.parse(main / "res/xml/locales_config.xml").getroot()
    assert [item.get(namespace + "name") for item in config.findall("locale")] == ["ar", "en"]


def verify_login(package):
    expected = {"Organization", "Email", "Password", "Sign in"}
    dump = "/data/local/tmp/ghaylstack-window.xml"
    try:
        for _ in range(24):
            result = subprocess.run(["adb", "shell", "uiautomator", "dump", dump], timeout=20,
                                    capture_output=True, check=False)
            if result.returncode == 0:
                xml = subprocess.run(["adb", "shell", "cat", dump], timeout=10, capture_output=True, check=False)
                if xml.returncode == 0 and xml.stdout.startswith(b"<?xml"):
                    nodes = ET.fromstring(xml.stdout).iter("node")
                    labels = {node.get(key) for node in nodes if node.get("package") == package
                              for key in ("text", "content-desc")}
                    if expected <= labels:
                        return
            time.sleep(2)
    finally:
        subprocess.run(["adb", "shell", "rm", "-f", dump], timeout=10, check=False, capture_output=True)
    sys.exit("The Android emulator did not render the expected sign-in controls.")


if sys.argv[1] == "config":
    verify_config(Path(sys.argv[2]))
else:
    verify_login(sys.argv[2])
