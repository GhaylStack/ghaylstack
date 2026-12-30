"""Run the disposable two-row recovery fixture without emitting test payloads."""
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
import json
import os
import re
import subprocess
import sys

METHOD = ("Integration.Tests.Tests.Caching.MembershipRecoveryTests."
          "Subscriber_loss_blocks_admission_and_recovery_rechecks_membership")
FIXTURE = Path("src/Tests/Integration.Tests/Tests/Caching/MembershipRecoveryTests.cs")
TYPES = (
    "TimeoutException", "InvalidOperationException", "NullReferenceException",
    "NotSupportedException", "ArgumentNullException", "ArgumentOutOfRangeException",
    "ArgumentException", "ObjectDisposedException", "SocketException", "IOException",
    "RedisConnectionException", "RedisTimeoutException", "RedisServerException",
    "HttpRequestException", "WebSocketException", "JsonException",
    "OperationCanceledException", "TaskCanceledException", "AggregateException",
    "HubException", "XunitException", "Assert.Equal", "Assert.True",
    "Assert.False", "Assert.IsType", "Assert.Contains", "Assert.NotNull",
    "Assert.Single", "Assert.Empty", "Assert.Throws", "Assert.NotEmpty",
    "Assert.Fail", "Assert.NotEqual", "Assert.InRange", "DockerApiException",
    "Missing container settings.", "Expected one Valkey port.", "No receiver socket to suspend.",
    "Unexpected receiver connection type.", "Cannot resolve scoped service",
    "Unable to resolve service", "The server has not been started", "Unable to find",
)
STATUS = (200, 201, 204, 400, 401, 403, 404, 405, 409, 412, 422, 429, 500, 502, 503)


def describe(result, bound):
    # The original TRX, standard output and every exception string stay off the log.
    message = result.findtext(".//{*}Message", "")
    stack = result.findtext(".//{*}StackTrace", "")
    marks = [t for t in TYPES if t in message]
    lines = [int(n) for n in re.findall(r"/MembershipRecoveryTests[.]cs:line ([0-9]{1,4})\b", stack)]
    actual = [n for n in STATUS if re.search(r"\bstatus code.*?\b"+str(n)+r"\b", message, re.I)]
    state = result.get("outcome")
    return dict(outcome=state if state in ("Passed", "Failed", "NotExecuted") else "Other",
                types=marks, http=actual, fixtureLines=[n for n in lines if 1 <= n <= bound][:10])


def main():
    env = os.environ
    sha = env["CANDIDATE_SHA"]
    if not (env.get("GITHUB_REPOSITORY") == "GhaylStack/ghaylstack"
            and env.get("GITHUB_REF") == "refs/heads/codex/qa-membership-evidence"
            and env.get("GITHUB_EVENT_NAME") == "push"
            and env.get("RUNNER_ENVIRONMENT") == "github-hosted"
            and env.get("RUNNER_OS") == "Linux"
            and re.fullmatch("[0-9a-f]{40}", sha)
            and subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip() == sha):
        return 2
    with TemporaryDirectory(dir=env["RUNNER_TEMP"]) as folder:
        cmd = ["dotnet", "test", "src/Tests/Integration.Tests/Integration.Tests.csproj",
               "-c", "Release", "--no-build", "--no-restore",
               "--filter", "FullyQualifiedName="+METHOD,
               "--results-directory", folder, "--logger", "trx;LogFileName=cases.trx"]
        outcome = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=630)
        path = Path(folder)/"cases.trx"
        if not path.exists():
            print("RECOVERY missing TRX")
            return 2
        data = path.read_bytes()
    parsed = ET.fromstring(data)
    cases = parsed.findall(".//{*}UnitTestResult")
    definitions = {test.get("id"):test.find("{*}TestMethod") for test in parsed.findall(".//{*}UnitTest")}
    if not all(definitions[r.get("testId")].attrib["className"] + "." +
               definitions[r.get("testId")].attrib["name"].split("(", 1)[0] == METHOD for r in cases):
        return 2
    bound = len(FIXTURE.read_bytes().splitlines())
    rows = [describe(r, bound) for r in cases]
    print("RECOVERY " + json.dumps(dict(sha=sha, trx=sha256(data).hexdigest(), rows=rows), sort_keys=True))
    totals = parsed.findall(".//{*}Counters")
    return int(outcome.returncode != 0 or len(cases) != 2 or len(totals) != 1
               or any(totals[0].get(k) != "2" for k in ("total", "executed", "passed"))
               or any(r["outcome"] != "Passed" for r in rows)
               or len({r.get("executionId") for r in cases if r.get("executionId")}) != 2
               or len({r.get("testId") for r in cases if r.get("testId")}) != 2)


if __name__ == "__main__":
    sys.exit(main())
