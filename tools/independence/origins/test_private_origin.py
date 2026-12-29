"""Offline checks only. The shell gets a fake AWS function and no executable PATH."""

import itertools
import json
import os
from pathlib import Path
import shlex
import shutil
import subprocess
import unittest

SCRIPT = Path(__file__).resolve().parents[3] / "deploy/docker/maintenance/private-origin.sh"
SHELL = os.environ.get("ORIGIN_TEST_SH") or shutil.which("sh") or (
    str(Path(os.environ.get("ProgramFiles", "C:/Program Files")) / "Git/bin/sh.exe")
)
HEAD = "head-bucket"
CREATE = "create-bucket"
GET = "get-bucket-policy --query Policy --output text"
DELETE = "delete-bucket-policy"
PREFIX = (
    "--endpoint-url http://rustfs:9000 --region us-east-1 "
    "--cli-connect-timeout 3 --cli-read-timeout 5 --no-cli-pager s3api"
)
SUFFIX = "--bucket ghaylstack-uploads"
SUCCESS = "Private origin: bucket exists and policy is absent."
DENIED = "An error occurred (AccessDenied) when calling the GetBucketPolicy operation: refused"
ABSENT = "\nAn error occurred (NoSuchBucketPolicy) when calling the GetBucketPolicy operation: absent"
MISSING = "An error occurred (404) when calling the HeadBucket operation: Not Found"
STATEMENT = {
    "Effect": "Allow",
    "Action": "s3:GetObject",
    "Resource": "arn:aws:s3:::ghaylstack-uploads/public/*",
    "Principal": {"AWS": ["*"]},
}
POLICY = {"Version": "2012-10-17", "Statement": [STATEMENT]}
KNOWN = json.dumps(POLICY)
UNKNOWN = json.dumps(POLICY | {"Id": "operator-policy"})
PRIVATE = (GET, 254, ABSENT)
OLD = (GET, 0, KNOWN)
READY = (HEAD, 0, "")
REMOVED = (DELETE, 0, "")


def harness(steps):
    # The response cursor is shared with subshells used for command substitution.
    # Only synthetic data enters the isolated shell, even when invoked in CI.
    calls = [step for step in steps if step is not None]
    stream = "\n".join(str(index) for index in range(len(calls)))
    replies = "\n".join(
        f"        {index}) printf '%s\\n' {shlex.quote(body)} "
        f"{'>&2' if status else ''}; return {status} ;;"
        for index, (_, status, body) in enumerate(calls)
    )
    return f"""\
PATH=/no-external-programs
export PATH
exec 3>&1
exec 4<<'TEST_STEPS'
{stream}
TEST_STEPS
sleep() {{ printf 'delay %s\\n' "$*" >&3; }}
aws() {{
    printf 'call' >&3
    printf '|%s' "$@" >&3
    printf '\\n' >&3
    if [ "$AWS_CLI_ERROR_FORMAT" != legacy ] || [ "$AWS_MAX_ATTEMPTS" != 1 ] || [ "$AWS_CLI_AUTO_PROMPT" != off ] ||
       [ -n "$AWS_PAGER" ] || [ "$AWS_EC2_METADATA_DISABLED" != true ] ||
       [ "$AWS_CONFIG_FILE" != /dev/null ] || [ "$AWS_SHARED_CREDENTIALS_FILE" != /dev/null ] ||
       [ -n "${{AWS_ENDPOINT_URL_S3:-}}${{AWS_ENDPOINT_URL:-}}${{HTTP_PROXY:-}}" ]; then
        printf '%s\\n' 'unexpected client configuration' >&3
        return 1
    fi
    IFS= read -r index <&4 || return 1
    case $index in
{replies}
        *) return 1 ;;
    esac
}}
"""


class OriginTests(unittest.TestCase):
    def simulate(self, steps, error=None, *, args=(), missing=None):
        env = {k: os.environ[k] for k in ("SYSTEMROOT", "WINDIR", "TEMP", "TMP") if k in os.environ}
        env.update(
            AWS_ACCESS_KEY_ID="unused-fixture-id",
            AWS_SECRET_ACCESS_KEY="unused-fixture-value",
            AWS_ENDPOINT_URL_S3="https://override.invalid",
            AWS_ENDPOINT_URL="https://override.invalid",
            HTTP_PROXY="https://proxy.invalid",
            AWS_MAX_ATTEMPTS="10",
            AWS_CLI_ERROR_FORMAT="yaml",
            AWS_CLI_AUTO_PROMPT="on",
            AWS_PAGER="interactive",
        )
        if missing:
            env.pop(missing)
        script = SCRIPT.read_bytes()
        self.assertNotIn(b"\r", script)
        result = subprocess.run(
            [SHELL, "-s", "--", *args],
            input=harness(steps).encode() + script,
            env=env,
            capture_output=True,
            timeout=12,
            check=False,
        )
        expected = [
            "delay 1" if step is None else "|".join(f"call {PREFIX} {step[0]} {SUFFIX}".split())
            for step in steps
        ]
        if error is None:
            expected.append(SUCCESS)
        self.assertEqual(result.returncode, int(error is not None), result.stderr)
        self.assertEqual(result.stdout.decode().splitlines(), expected)
        self.assertEqual(result.stderr.decode().splitlines(), [f"Private origin: {error}"] if error else [])

    def test_reject_overrides_and_missing_credentials_before_any_call(self):
        self.simulate([], "Unexpected arguments.", args=("different-bucket",))
        for field in ("AWS_ACCESS_KEY_ID", "AWS_SECRET_ACCESS_KEY"):
            self.simulate([], "Missing runtime credentials.", missing=field)

    def test_ready_after_transient_outage_then_created_and_verified(self):
        self.simulate([(HEAD, 255, "unreachable"), None, (HEAD, 254, MISSING),
                       (CREATE, 0, "created"), READY, PRIVATE])
        self.simulate([(HEAD, 254, MISSING.replace("404", "NoSuchBucket")),
                       (CREATE, 0, "created"), READY, (GET, 254, ABSENT.lstrip())])

    def test_cli_error_prefix_and_legacy_output(self):
        error = "aws: [ERROR]: "
        self.simulate([(HEAD, 254, "\n" + error + MISSING), (CREATE, 0, "created"),
                       READY, (GET, 254, error + ABSENT.lstrip())])
        for prefix in ("aws: [INFO]: ", error * 2, "unexpected " + error):
            self.simulate([READY, (GET, 254, prefix + ABSENT.lstrip())], "Policy lookup failed.")

    def test_bounded_client_includes_zero_retry_suffix(self):
        def exhausted(message, attempts=0):
            return "\naws: [ERROR]: " + message.strip().replace(
                "operation:", f"operation (reached max retries: {attempts}):"
            )
        self.simulate([(HEAD, 254, exhausted(MISSING)), (CREATE, 0, ""), READY,
                       (GET, 254, exhausted(ABSENT))])
        self.simulate([(HEAD, 254, exhausted(MISSING, 1)), None, READY, PRIVATE])
        for diagnostic in (exhausted(ABSENT, 2), exhausted(DENIED), exhausted(ABSENT) + "\nmore"):
            self.simulate([READY, (GET, 254, diagnostic)], "Policy lookup failed.")

    def test_parallel_creator_requires_positive_confirmation(self):
        self.simulate([(HEAD, 254, MISSING), (CREATE, 254, "peer won"), READY, PRIVATE])
        self.simulate([(HEAD, 254, MISSING), (CREATE, 254, "failure")] +
                      [(HEAD, 254, MISSING), None] * 19 + [(HEAD, 254, MISSING)],
                      "Bucket readiness could not be confirmed.")

    def test_never_ready_does_not_create_or_query_policy(self):
        down = (HEAD, 255, "timeout")
        self.simulate([down, None] * 19 + [down], "Bucket readiness could not be confirmed.")
        self.simulate([(HEAD, 254, "An error occurred (403) when calling the HeadBucket operation: forbidden")],
                      "Bucket access denied.")

    def test_ambiguous_head_response_never_requests_creation(self):
        for status, message in [(255, MISSING), (254, MISSING + "\nextra"), (254, "404")]:
            self.simulate([(HEAD, status, message), None, READY, PRIVATE])

    def test_restart_after_removal_needs_no_write(self):
        self.simulate([READY, OLD, OLD, REMOVED, PRIVATE])
        self.simulate([READY, PRIVATE])

    def test_equivalent_order_spacing_and_single_value_spellings(self):
        principals = ["*", {"AWS": "*"}, {"AWS": ["*"]}]
        for index, keys in enumerate(itertools.permutations(STATEMENT)):
            statement = {key: STATEMENT[key] for key in keys}
            statement["Principal"] = principals[index % 3]
            if index & 1:
                statement["Resource"] = [statement["Resource"]]
            if index & 2:
                statement["Action"] = [statement["Action"]]
            value = statement if index & 4 else [statement]
            policy = {"Statement": value, "Version": "2012-10-17"}
            if index & 8:
                policy = dict(reversed(policy.items()))
            body = "\t" + json.dumps(policy, indent="\t").replace("\n", "\r\n") + " \t"
            with self.subTest(keys=keys):
                self.simulate([READY, (GET, 0, body), OLD, REMOVED, PRIVATE])

    def test_unrecognized_policy_never_deleted(self):
        changes = [
            {"Effect": "Deny"}, {"Principal": {"AWS": ["*", "*"]}}, {"Principal": {"AWS": "user"}},
            {"Principal": {"AWS": "*", "Service": "*"}}, {"Action": "s3:*"},
            {"Action": ["s3:GetObject", "s3:PutObject"]}, {"Action": "s3:Get Object"},
            {"Resource": "arn:aws:s3:::other/public/*"}, {"Resource": "arn:aws:s3:::ghaylstack-uploads/*"},
            {"Resource": [STATEMENT["Resource"], "*"]}, {"Condition": {}}, {"Sid": "operator"},
        ]
        bodies = [json.dumps(POLICY | {"Statement": [STATEMENT | edit]}) for edit in changes]
        bodies.extend([
            "", "null", "None", UNKNOWN, KNOWN + "{}", KNOWN[:-1], KNOWN + " " * 20480,
            KNOWN.replace("2012-10-17", "2008-10-17"), KNOWN.replace("public/", "private/"),
            KNOWN.replace("public/", r"public\/"), KNOWN.replace(" ", "\v"),
            KNOWN.replace('"Action":', '"Action":"s3:GetObject","Action":'),
            KNOWN.replace('"Version":', '"Version":"2012-10-17","Version":'),
            KNOWN.replace('"Effect": "Allow",', ""), KNOWN.replace("}]", ",}]"),
            json.dumps(POLICY | {"Statement": [STATEMENT, STATEMENT]}),
        ])
        for index, body in enumerate(bodies):
            with self.subTest(index=index):
                self.simulate([READY, (GET, 0, body)], "Unrecognized policy. Operator review required.")

    def test_absence_needs_exact_service_code_operation_and_status(self):
        self.simulate([READY, (GET, 0, ABSENT)], "Unrecognized policy. Operator review required.")
        for status, diagnostic in [
            (254, DENIED), (255, ABSENT), (254, "404"), (254, "policy API unavailable"),
            (254, ABSENT.replace("GetBucketPolicy", "HeadBucket")),
            (254, ABSENT.replace("NoSuchBucketPolicy", "NoSuchBucket")),
            (254, ABSENT + "\nunexpected diagnostic"), (254, DENIED + ABSENT),
        ]:
            with self.subTest(status=status, diagnostic=diagnostic):
                self.simulate([READY, (GET, status, diagnostic)], "Policy lookup failed.")

    def test_second_read_protects_operator_change_or_peer_removal(self):
        self.simulate([READY, OLD, (GET, 0, UNKNOWN)], "Unrecognized policy. Operator review required.")
        self.simulate([READY, OLD, (GET, 254, DENIED)], "Policy lookup failed.")
        self.simulate([READY, OLD, PRIVATE])

    def test_confirm_removal_even_if_delete_fails(self):
        denied = (DELETE, 254, DENIED.replace("GetBucketPolicy", "DeleteBucketPolicy"))
        race = (DELETE, 254, ABSENT.replace("GetBucketPolicy", "DeleteBucketPolicy"))
        for removal, final in [(REMOVED, OLD), (denied, OLD), (denied, PRIVATE)]:
            self.simulate([READY, OLD, OLD, removal, final], "Policy removal could not be confirmed.")
        self.simulate([READY, OLD, OLD, race, PRIVATE])
        self.simulate([READY, OLD, OLD, REMOVED, (GET, 254, DENIED)], "Policy lookup failed.")
        self.simulate([READY, OLD, OLD, REMOVED, (GET, 0, UNKNOWN)],
                      "Unrecognized policy. Operator review required.")


if __name__ == "__main__":
    unittest.main()
