"""Run the Android emulator smoke against a disposable generated backend."""

from contextlib import suppress
import http.client
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from threading import Event, Thread
from urllib.parse import urlsplit

import native_linux


class BackendRequest(BaseHTTPRequestHandler):
    timeout = 15

    def log_message(self, _format, *args):
        pass

    def relay(self):
        path = urlsplit(self.path)
        if path.scheme or path.netloc or not path.path.startswith("/api/v1/"):
            self.send_error(404)
            return
        if self.headers.get("Upgrade") or self.headers.get("Transfer-Encoding"):
            self.send_error(400)
            return

        try:
            size = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            self.send_error(400)
            return
        if not 0 <= size <= 256 * 1024:
            self.send_error(413)
            return

        forwarded = {
            name: self.headers[name]
            for name in ("Accept", "Accept-Language", "Authorization", "Content-Type", "Tenant", "X-Ghayl-App")
            if name in self.headers
        }
        backend = http.client.HTTPSConnection(
            "localhost", self.server.backend_port, context=self.server.tls, timeout=15,
        )
        try:
            body = self.rfile.read(size) if size else None
            backend.request(self.command, self.path, body=body, headers=forwarded)
            response = backend.getresponse()
            payload = response.read(4 * 1024 * 1024 + 1)
            if 300 <= response.status < 400 or len(payload) > 4 * 1024 * 1024:
                self.send_error(502)
                return
        except (OSError, http.client.HTTPException):
            self.send_error(502)
            return
        finally:
            backend.close()

        self.send_response(response.status)
        for name in ("Content-Type", "ETag", "Retry-After", "WWW-Authenticate"):
            if response.getheader(name):
                self.send_header(name, response.getheader(name))
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)
        if self.command == "POST" and path.path == "/api/v1/identity/token/issue" and response.status == 200:
            self.server.fixture_sign_in.set()

    do_GET = do_POST = relay


class BackendRelay(ThreadingHTTPServer):
    def __init__(self, tls, port=15099, backend_port=7030):
        super().__init__(("127.0.0.1", port), BackendRequest)
        self.tls = tls
        self.backend_port = backend_port
        self.fixture_sign_in = Event()


def reverse(adb, *args):
    try:
        return subprocess.run(
            [*adb, *args], capture_output=True, text=True, check=True, timeout=15,
        ).stdout
    except (OSError, subprocess.SubprocessError):
        raise RuntimeError("Android reverse operation failed") from None


def android_journey(app, tls):
    serial = os.environ["ANDROID_SERIAL"]
    port = "tcp:15099"
    env = dict(
        os.environ,
        MOBILE_TEST_PACKAGE=os.environ["MOBILE_ANDROID_ID"],
        MOBILE_FIXTURE_TENANT="acme",
        MOBILE_FIXTURE_EMAIL="admin@acme.com",
        MOBILE_FIXTURE_PASSWORD=native_linux.demo_password(app),
    )
    smoke = Path(__file__).resolve().parents[2] / "clients/mobile/tests/android-smoke.py"
    adb = ["adb", "-s", serial, "reverse"]
    with BackendRelay(tls) as relay:
        worker = Thread(target=relay.serve_forever, daemon=True)
        worker.start()
        reverse_installed = False
        completed = False
        try:
            reverse(adb, "--no-rebind", port, port)
            reverse_installed = True
            mappings = reverse(adb, "--list").splitlines()
            native_linux.need(
                any(mapping.split()[-2:] == [port, port] for mapping in mappings),
                "Android reverse mapping could not be verified",
            )
            try:
                subprocess.run(
                    [sys.executable, "-u", smoke], env=env,
                    capture_output=True, check=True, timeout=360,
                )
            except subprocess.TimeoutExpired:
                with suppress(OSError, subprocess.SubprocessError):
                    subprocess.run(
                        ["adb", "-s", serial, "shell", "rm", "-f", "/sdcard/mobile-acceptance.xml"],
                        capture_output=True, check=False, timeout=15,
                    )
                raise RuntimeError("Android backend smoke timed out") from None
            except (OSError, subprocess.CalledProcessError) as exc:
                # No output from adb, the credentials or the UI hierarchy may enter a job log.
                failure = getattr(exc, "stderr", None) or b""
                screens = ("Organization", "Email", "Password", "Sign in", "Workspace", "Account",
                           "Dark", "العربية", "المظهر", "English", "Light", "Appearance", "Switch organization")
                stage = next((key for key in screens if ("Missing control " + key).encode() in failure), "device")
                authenticated = relay.fixture_sign_in.is_set()
                raise RuntimeError(
                    f"Android backend smoke failed at {stage}, successful backend sign-in={authenticated}"
                ) from None
            native_linux.need(relay.fixture_sign_in.is_set(), "Android sign-in did not reach the disposable backend")
            completed = True
        finally:
            try:
                if reverse_installed:
                    reverse(adb, "--remove", port)
            except RuntimeError:
                if completed:
                    raise
            finally:
                relay.shutdown()
                worker.join()
    native_linux.need(not native_linux.listening(15099), "Loopback relay still listening")


def main(feed, source):
    os.umask(0o077)
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(143))
    with tempfile.TemporaryDirectory(prefix="mobile-backend-", dir=os.getenv("RUNNER_TEMP")) as work:
        native_linux.run(Path(work), Path(feed).resolve(), source, backend_probe=android_journey)
    with Path(os.environ["GITHUB_STEP_SUMMARY"]).open("a", encoding="utf-8") as summary:
        summary.write(
            f"\n### Android Emulator with disposable backend\n\n"
            f"Source `{source}`. API 36 x86-64 emulator and disposable Linux Docker backend.\n\n"
            "The existing Android smoke passed real sign-in, English and Arabic, light and dark themes, "
            "foreground restore and return to the organization sign-in screen. The relay observed "
            "HTTP 200 from the backend sign-in endpoint. Scoped shutdown passed.\n\n"
            "This debug emulation covers foreground restore. Offline reconnect, production signing, "
            "physical devices, push and iOS remain outside this job.\n"
        )


if __name__ == "__main__":
    main(*sys.argv[1:])
