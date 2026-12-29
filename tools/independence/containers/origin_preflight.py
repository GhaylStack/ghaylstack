"""Run only the dedicated bootstrap on a new internal Compose network."""
import json
import subprocess
import sys
import tempfile
from pathlib import Path

from proof import Deployment, emit, failure, require, validate_model, verify_checkouts

MARKERS = (
    "Missing runtime credentials.", "Bucket readiness could not be confirmed.", "Policy lookup failed.",
    "Permission denied", "Bucket access denied.", "Policy removal could not be confirmed.",
    "Unrecognized policy. Operator review required.", "not found", "cannot open", "syntax error",
    "An error occurred (404)", "NoSuchBucket", "NoSuchBucketPolicy", "AccessDenied",
    "InvalidAccessKeyId", "endpoint URL", "NoSuchKey", "Unknown options", "No such file",
    "SignatureDoesNotMatch", "Policy is absent", "Unable to locate credentials", "Could not connect",
    "aws: [ERROR]:", "when calling the HeadBucket operation:", "max retries", "reached max",
    "Access Denied", "An error occurred", "exception", "config file", "profile", "permission denied",
    "argument", "invalid choice", "environment", "No such file or directory", "unsupported",
    "InvalidConfig", "invalid value", "usage:", "error-format", "credentials", "not a regular file",
    "warning", "dev/null", "locale", "Unable", "operation (", "cli_auto_prompt", "request id",
    "Unable to parse", "s3api", "HeadBucket", "GetBucketPolicy", "Bad Request", "No module named",
)


def marker_result(step, code, output):
    flags = [m for m in MARKERS if m.lower().encode() in output.lower()]
    emit(step, False, exit=code, markers=flags, lines=len(output.splitlines()))


def diagnose_cli(job):
    # Reuse only the pinned initializer's environment and request/parser helpers.
    # Never print raw diagnostics or bucket policy. This runs on an internal,
    # per-job network and volume that has already failed provisioning.
    script = (job.root / "deploy/docker/maintenance/private-origin.sh").read_bytes()
    prefix, fence, _ = script.partition(b"\nwait_for_bucket() {")
    require(fence and b"service_error()" in prefix)
    for variant, delta in (
        ("configured", ""),
        ("default-files", "unset AWS_CONFIG_FILE AWS_SHARED_CREDENTIALS_FILE"),
        ("default-client", "unset AWS_MAX_ATTEMPTS AWS_CLI_ERROR_FORMAT AWS_CONFIG_FILE AWS_SHARED_CREDENTIALS_FILE"),
    ):
        probe = prefix + b"\n" + delta.encode() + b"""
request head-bucket
if service_error 404 HeadBucket; then exit 0; fi
if [ "$status" = 0 ]; then exit 0; fi
printf '%s' "$reply" >&2
exit "$status"
"""
        label = "diagnostic-cli-" + variant
        try:
            job.docker(*job.compose, "run", "-T", "--no-deps", "--rm", "--entrypoint", "/bin/sh",
                       "rustfs-init", "-s", data=probe, timeout=35)
            emit(label, True)
        except subprocess.CalledProcessError as error:
            marker_result(label, error.returncode, error.stderr or b"")


def inspect_origin(job):
    root = job.root
    job.phase = "origin-model"
    model = json.loads(job.docker(*job.compose, "config", "--format", "json"))
    validate_model(model, root, job.env)
    job.ensure_unused()
    for name in ("rustfs-init", "rustfs"):
        job.phase = "origin-build-" + name
        job.docker(*job.compose, "build", name, timeout=660)
        emit(job.phase, True)
    job.phase = "origin-storage"
    try:
        job.docker(*job.compose, "up", "-d", "--no-deps", "--wait", "--wait-timeout", "100",
                   "--no-build", "--pull", "never", "rustfs", timeout=140)
        networks = json.loads(job.docker("network", "inspect", job.project + "_default"))
        require(len(networks) == 1 and networks[0]["Internal"] and networks[0]["Driver"] == "bridge")
        require(all(not x.get("PublishedPort") for x in model["services"]["rustfs"].get("ports", ())))
        for mode in ("fresh", "restart"):
            job.phase = "origin-" + mode
            try:
                body = job.docker(*job.compose, "run", "-T", "--no-deps", "--rm", "rustfs-init", timeout=180)
            except subprocess.CalledProcessError as error:
                marker_result(job.phase, error.returncode, (error.stdout or b"") + (error.stderr or b""))
                diagnose_cli(job)
                for operation in ("head-bucket", "get-bucket-policy"):
                    try:
                        job.docker(*job.compose, "run", "-T", "--no-deps", "--rm", "--entrypoint",
                                   "/usr/local/bin/aws", "rustfs-init", "--endpoint-url", "http://rustfs:9000",
                                   "--region", "us-east-1", "--cli-connect-timeout", "3", "--cli-read-timeout",
                                   "5", "--no-cli-pager", "s3api", operation, "--bucket", "ghaylstack-uploads",
                                   timeout=35)
                        emit("diagnostic-" + operation, True)
                    except subprocess.CalledProcessError as api_error:
                        marker_result("diagnostic-" + operation, api_error.returncode,
                                      (api_error.stdout or b"") + (api_error.stderr or b""))
                raise
            require(b"Private origin: bucket exists and policy is absent." in body)
            emit(job.phase, True)
    finally:
        previous = job.phase
        job.phase = "origin-cleanup"
        job.docker(*job.compose, "down", "--volumes", "--timeout", "10", timeout=150)
        job.ensure_unused()
        emit(job.phase, True)
        job.phase = previous


def main():
    job = None
    try:
        root = verify_checkouts()
        with tempfile.TemporaryDirectory(prefix="origin-proof-") as folder:
            job = Deployment(root, Path(folder))
            inspect_origin(job)
    except Exception as error:
        failure(job.phase if job else "source", error)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
