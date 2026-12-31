"""Exercise both the production verifier and its negative paths using ephemeral test-only keys."""
import base64
from contextlib import contextmanager
import copy
import datetime as dt
import hashlib
import json
from pathlib import Path
import os
from unittest.mock import patch
import subprocess
import tempfile
import unittest

import evidence
import decision as d
import scan
from reviews import AREAS, SNAPSHOTS


class IdentityTests(unittest.TestCase):
    def test_operational_vocabulary(self):
        for word in ("FullStackHero", "FSH_X", "FshUser", "FshRole", "FshRoleClaim", "X-FSH-App",
                     "fsh-signalr", "fsh.events", "uploads/fshuser", "HeroRealtimeExtensions",
                     "FSH.Framework", "fSh_user", "FSHAdmin", r"F\u0053H_User", "ＦＳＨ_ADMIN",
                     '"FS" + "H_App"', "f&#115;h.events", "X-%46SH-App"):
            self.assertTrue(scan.marker(word),word)

    def test_earlier_positives_and_relocated_imports(self):
        paths = scan.reviewed_paths()
        self.assertEqual(len(paths), len(set(paths)))
        self.assertGreaterEqual(len(paths), 33)
        for sample in ("RedisQuotaService.cs", "TenantProvisioningService.cs", "WebhookDispatcher.cs"):
            self.assertTrue(any(p.endswith("/" + sample) for p in paths))

    def test_fingerprints_precede_path_exclusions_and_preserve_source(self):
        data = b"namespace GhaylStack.Tools;\nclass Tool { int Get() => 10; }"
        reference = {scan.lineage_digest(data)}
        other = data.replace(b"10", b"11")
        inputs = [
            ("docs/independence/moved.md", b"\xef\xbb\xbf" + data.replace(b"\n", b"\r\n")),
            ("src/other.cs", data.replace(b"GhaylStack", b"FSH.Starter")),
            ("src/third.bin", data.replace(b"GhaylStack", b"FSH")),
            ("src/no.cs", other),
            ("src/annotated.cs", data + b" // more"),
        ]
        seen = []
        self.assertEqual(list(scan.inspect_contents(iter(inputs), reference, seen)), inputs)
        self.assertEqual(seen, [path for path, _ in inputs[:3]])

    def test_common_words(self):
        for word in ("sha256", "grocery refresh", "Offshore", "Hero", "fullstack|hero", "localhost"):
            self.assertFalse(scan.marker(word),word)

    def snapshots(self,before,after):
        def build(items):
            return {p:("100644","blob",hashlib.sha256(data).hexdigest()) for p,data in items.items()}
        return scan.compare(build(before),build(after),before.items(),after.items())

    def test_moving_or_duplicating_legacy_lines_is_not_allowed(self):
        v=b"key=FSH_A"
        old={"src/a.env":v}
        self.assertFalse(self.snapshots(old,old)["violations"])
        self.assertEqual(len(self.snapshots(old,old)["operational"]),1)
        for now in ({"src/b.env":v},{"src/a.env":v+b"\n"+v},{"src/a.env":b"key=FSH_B"}):
            self.assertTrue(self.snapshots(old,now)["violations"])

    def test_scanner_allowance_is_bound_to_exact_path_line_and_quantity(self):
        path, digest = scan.DETECTOR
        line = b'LEGACY = re.compile(rb"fullstackhero|(?<![a-z0-9])fsh(?:user|role|[^a-z0-9]|$)|herorealtimeextensions", re.I)'
        self.assertEqual(hashlib.sha256(line).hexdigest(),digest)
        self.assertFalse(self.snapshots({}, {path:line})["violations"])
        for name, value in ((path,line+b"\n"+line),(path,line+b" # change"),("src/check.py",line)):
            self.assertEqual(1,len(self.snapshots({}, {name:value})["violations"]))

    def test_reviewed_detector_needs_exact_bytes_location_and_marker_positions(self):
        path = "tools/independence/compliance/model.py"
        probe = b'# fixture\nname="FullStackHero"\n'
        digest = hashlib.sha256(probe).hexdigest()
        instructions = tuple(scan.matches(path,probe))
        self.assertEqual(len(instructions),1)
        with patch.dict(scan.COMPLIANCE_CHECKS, {path:(digest,instructions)}, clear=True):
            self.assertFalse(self.snapshots({}, {path:probe})["violations"])
            for name, data in ((path,probe+probe), (path,probe+b"# modified\n"),
                               ("src/model.py",probe), (path.replace("model","audit"),probe)):
                self.assertTrue(self.snapshots({}, {name:data})["violations"])
        with patch.dict(scan.COMPLIANCE_CHECKS, {path:(digest,((3,instructions[0][1]),))}, clear=True):
            self.assertTrue(self.snapshots({}, {path:probe})["violations"])

    def test_reviewed_detector_manifest_contains_no_directory_exclusions(self):
        self.assertEqual([2,3,4],sorted(len(markers) for _,markers in scan.COMPLIANCE_CHECKS.values()))
        for name,(fingerprint,markers) in scan.COMPLIANCE_CHECKS.items():
            self.assertRegex(name,r"^tools/independence/compliance/(?:model|provenance|test_compliance)\.py$")
            self.assertRegex(fingerprint,r"^[0-9a-f]{64}$")
            self.assertEqual(len(markers),len(set(markers)))
            for line,digest in markers:
                self.assertGreater(line,0)
                self.assertRegex(digest,r"^[0-9a-f]{64}$")

    def test_registered_detectors_match_git_and_only_at_the_reviewed_locations(self):
        root = Path(scan.__file__).resolve().parents[3]
        for path, (digest, markers) in scan.COMPLIANCE_CHECKS.items():
            with self.subTest(path=path):
                original = subprocess.check_output([
                    "git", "--no-replace-objects", "--no-lazy-fetch", "-C", str(root),
                    "cat-file", "blob", "HEAD:" + path,
                ])
                self.assertEqual(hashlib.sha256(original).hexdigest(), digest)
                self.assertEqual(tuple(scan.matches(path, original)), markers)
                result = self.snapshots({}, {path: original})
                self.assertEqual(result["violations"], [])
                self.assertEqual(result["exempt"]["compliance detector"], len(markers))
                duplicate = original.splitlines()[markers[0][0] - 1]
                for target, changed, count in (
                    ("src/detector.py", original, len(markers)),
                    (path, b"\n" + original, len(markers)),
                    (path, original + b"\n", len(markers)),
                    (path, original + b"\n" + duplicate + b"\n", len(markers) + 1),
                ):
                    self.assertEqual(len(self.snapshots({}, {target: changed})["violations"]), count)
                executable = {path: ("100755", "blob", digest)}
                rejected = scan.compare({}, executable, [], [(path, original)])
                self.assertEqual(len(rejected["violations"]), len(markers))

    def test_control_register_rejects_tampering_and_foreign_baselines(self):
        data = Path(scan.__file__).with_name("runtime-comparisons.tsv").read_bytes()
        rows = [line.split("\t") for line in data.decode().splitlines()]
        base = {p:("100644","blob",oid) for p,oid,*_ in rows}
        self.assertEqual(len(scan.read_comparisons(data,base)),428)
        self.assertEqual(len(scan.read_comparisons(data.replace(b"\r\n",b"\n").replace(b"\n",b"\r\n"),base)),428)
        for modified in (data+b"\n",data.splitlines(keepends=True)[0],data.replace(b".cs",b".sh",1)):
            with self.assertRaises(ValueError):
                scan.read_comparisons(modified,base)
        with self.assertRaises(ValueError):
            scan.read_comparisons(data,{})

    def test_runtime_comparisons_survive_path_changes_and_aliases(self):
        payload = b"namespace GhaylStack.Storage;\nclass A { int Measure() => 27; }"
        control = {scan.lineage_digest(payload):"src/Storage/A.cs"}
        items = [("docs/independence/changed.md",payload),
                 ("b.dll",payload.replace(b"GhaylStack",b"FSH.Starter").replace(b"\n",b"\r\n")),
                 ("x.cs",payload.replace(b"27",b"28"))]
        found = []
        self.assertEqual(list(scan.find_pending(iter(items),control,found)),items)
        self.assertEqual([item["path"] for item in found],[items[0][0],items[1][0]])
        self.assertEqual({item["control"] for item in found},{"src/Storage/A.cs"})

    def test_old_framework_composition_names_block_operational_release(self):
        for identifier in (b"AddHeroCaching", b"UseHeroPlatform", b"MapHeroRealtime", b"ConfigureHeroDatabase"):
            change={"src/P.cs":identifier}
            self.assertEqual(1,len(self.snapshots(change,change)["operational"]))
            self.assertEqual(1,len(self.snapshots({},change)["violations"]))
        self.assertFalse(self.snapshots({},{"src/P.cs":b"AddGhaylCaching"})["violations"])

    def test_paths_and_metadata_not_just_contents(self):
        for name in ("src/FSH/Web.cs","src/FshUser.cs","templates/FSH_API.xml"):
            self.assertTrue(self.snapshots({}, {name:b"ok"})["violations"])

    def test_migrations_frozen_not_blanket_exempt(self):
        p=scan.MIGRATIONS+"Identity/20220101123456_First.cs"
        old={p:b"FSH_A"}
        self.assertFalse(self.snapshots(old,old)["violations"])
        for v in ({},{p:b"code"},{p:b"FSH_A",p.replace("First","Next"):b"FSH_A"}):
            self.assertTrue(self.snapshots(old,v)["violations"])

    def test_license_preservation(self):
        old={"LICENSE":b"fullstackhero notice"}
        self.assertTrue(self.snapshots(old,{})["violations"])
        self.assertTrue(self.snapshots(old,{"LICENSE":b"notice"})["violations"])
        self.assertFalse(self.snapshots(old,{"LICENSE":b"fullstackhero notice\nnew license"})["violations"])
        self.assertTrue(self.snapshots({},{"licenses/run.cs":b"FSH.X"})["violations"])

    def test_utf16_and_binary_source(self):
        self.assertTrue(list(scan.matches("build.ps1","FSH_APP".encode("utf-16"))))
        with self.assertRaises(ValueError):list(scan.matches("app.cs",b"\0x"))


def encode(value):
    return base64.b64encode(value).decode("ascii")


@contextmanager
def fixture_environment(**changes):
    # Clearing all of os.environ on Windows loses empty values in unrelated Git configuration.
    previous = {key: os.environ.get(key) for key in changes}
    try:
        os.environ.update(changes)
        yield
    finally:
        for key, value in previous.items():
            if value is None:
                os.environ.pop(key, None)
            else:
                os.environ[key] = value


class PilotFixture(unittest.TestCase):
    source = (b"route.RequirePermission(policy);\nroute.RequireAuthorization();\n"
              + b"ExerciseFixture();\n" * 8)

    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = Path(cls.temp.name)
        cls.database = cls.root / "objects.git"
        subprocess.run(["git", "init", "--bare", "--quiet", str(cls.database)], check=True)
        cls.oid = subprocess.check_output(["git", "--git-dir=" + str(cls.database), "hash-object",
                                           "-w", "--stdin"], input=cls.source).decode().strip()
        cls.trust = {}
        for role in (*d.ROLES,"owner"):
            key = str(cls.root / role)
            subprocess.run(["openssl","genpkey","-algorithm","ed25519","-out",key],check=True)
            cls.trust[role]=encode(subprocess.check_output(["openssl","pkey","-in",key,"-pubout","-outform","DER"]))

    def setUp(self):
        scope=hashlib.sha256((d.REPO+"\n").encode()).hexdigest()
        self.enterContext(fixture_environment(GHAYL_REPOSITORY_SET_SHA256=scope, GIT_DIR=str(self.database)))
        self.local=dict(inherited=[],operational=[],violations=[],comparisonControls=428,pendingComparisons=[],commit="a"*40,tree="b"*40)
        self.files={"src/component.cs":{"oid":self.oid,"mode":"100644"}}
        example=b"isolated test verifier input"
        h=hashlib.sha256(example).hexdigest()
        now=dt.datetime.now(dt.timezone.utc)
        self.release=dict(version="2.0.0",sha256=h,commit=self.local["commit"],api="",migrator="")
        self.doc=dict(
            schema="ghayl.independence.v1",repository=d.REPO,commit=self.local["commit"],
            tree=self.local["tree"],baseline=d.BASE,references=sorted(d.BASE_REFERENCES),
            issuedAt=(now-dt.timedelta(minutes=1)).isoformat(),expiresAt=(now+dt.timedelta(minutes=5)).isoformat(),
            decision=d.VERIFIED,qualityTenths=95,counts={k:0 for k in d.ZERO},
            reviewers={k:"test-reviewer-"+k for k in d.ROLES},
            checks={k:{"executed":1,"evidence":h,"result":"pass"} for k in d.CHECKS},
            reports={k:h for k in d.EVIDENCE},attachments={h:encode(example)},
            organizationCount=1,organizationComplete=True,repositories={d.REPO:self.local["commit"]},
            files={p:dict(ref,origin="original",evidence=h,author="test-author",component="test") for p,ref in self.files.items()},
            modules={"test":{"lines":10,"covered":9,"sensitive":True,"qualityTenths":95}},
            ownerApproval=dict(self.release),
        )

        self.create_records()

    def create_records(self):
        """Exercise only an ephemeral test project. No release evidence is generated."""
        h = evidence.checksum
        self.doc["attachments"] = {}
        self.doc["schema"] = "ghayl.independence.v2"
        self.doc["files"]["src/component.cs"]["contributors"] = ["test-author"]
        plans = {}
        outcomes = {}
        runs = {}
        for name, check in self.doc["checks"].items():
            suite = dict(platform="synthetic", discovered=["case"], total=1, executed=1,
                         passed=1, failed=0, skipped=0, filtered=0)
            run = self.attach(self.record("run", name, id="fixture-" + name, tool="unit", suites={"unit":suite}))
            runs[name] = run
            observation = self.attach(self.record("observation", name, run=run, case="case", suite="unit",
                                      platform="synthetic", execution="one", result="pass",
                                      detail="Isolated verifier test event"))
            row = self.record("check", name, tool="unit", run=run,
                              cases={"case":dict(observation=observation, result="pass",
                                                 suite="unit", platform="synthetic")})
            check["evidence"] = self.attach(row)
            outcomes[name] = dict(required=1, passed=1, failed=0, skipped=0, receipt=check["evidence"])
            plans[name] = evidence.case_plan(row)
        origin = self.receipt("origin", "src/component.cs", reviewer=self.doc["reviewers"]["04"],
                              oid=self.oid, decision="original",
                              comparisons={key: "Fixture comparison" for key in self.doc["references"]})
        entries = {"src/component.cs": dict(decision="original", oid=self.oid, record=origin,
                                           rationale="Isolated verifier test")}
        sbom = {"bomFormat":"CycloneDX","specVersion":"1.6","metadata":{"component":{"bom-ref":"root"}},
                "components":[{"name":name,"version":"1","bom-ref":name} for name in ("library","leaf")],
                "dependencies":[{"ref":"root","dependsOn":["library"]},{"ref":"library","dependsOn":["leaf"]},
                                {"ref":"leaf","dependsOn":[]}]}
        validation = self.receipt("validation", "sbom", sbom=h(sbom), tool="unit", specVersion="1.6",
                                  valid=True, errors=[])
        rights = {}
        for key in ("root", "library", "leaf"):
            item = dict(license="MIT", compliant=True, noticesPreserved=True)
            item["record"] = self.receipt("rights", key, reviewer=self.doc["reviewers"]["29"],
                                          sbom=h(sbom), basis="Fixture rights review", **item)
            rights[key] = item
        release = {}
        for name in ("GhaylStack.CLI", "GhaylStack.NET.StarterKit"):
            key = name + ".2.0.0.nupkg"
            fixture = ("Synthetic gate fixture " + name).encode()
            item = dict(sha256=hashlib.sha256(fixture).hexdigest(), size=len(fixture))
            item["composition"] = self.receipt("composition", key, tool="unit", sbom=h(sbom),
                                               components=sorted(rights), **item)
            item["origin"] = self.receipt("build", key, builder="unit", id="fixture-" + name,
                                          version="2.0.0", inputs=["src/component.cs"], **item)
            release[key] = dict(item, approved=True)
        checksums = "".join(item["sha256"] + "  " + name + "\n" for name, item in release.items())
        self.release["sha256"] = hashlib.sha256(checksums.encode("ascii")).hexdigest()
        self.doc["ownerApproval"] = dict(self.release)
        samples = {}
        for name in ("latency","throughput","memory"):
            record = self.record("samples", name, metric=name, unit="test", pairs=[
                dict(index=1, baseline=3, observed=5), dict(index=2, baseline=5, observed=3)])
            samples[name] = dict(direction="min" if name=="throughput" else "max", baseline=4, limit=4,
                                 observed=4, pairs=2, record=self.attach(record), metric=name, unit="test")
        inventory = {"src/component.cs": dict(sha256=hashlib.sha256(self.source).hexdigest(),
                                               lines=list(range(1, 11)), required=[1, 2],
                                               rationale="Synthetic authorization calls")}
        hits = [[n, 1 if n <= 9 else 0] for n in range(1, 11)]
        coverage_run = dict(check="authorization", suite="unit", run=runs["authorization"],
                            files={"src/component.cs":dict(oid=self.oid, hits=hits)})
        raw = self.attach(self.record("lines", "test", platform="synthetic", tool="unit", runs=[coverage_run]))
        measured = dict(lines=10, covered=9, report=raw, independent=True, unmeasured=0,
                        platform="synthetic", tool="unit", suites={"authorization":["unit"]})
        rubric = self.receipt("rubric", "test", reviewer=self.doc["reviewers"]["30"], scoreTenths=95,
                              findings={area:"Fixture finding" for area in AREAS})
        scans = {}
        for name, ids in dict(direct=["library"], transitive=["leaf"], source=["src/component.cs"],
                              artifacts=sorted(release)).items():
            record = self.receipt("scan", name, tool="unit",
                                  targets={key:dict(complete=True, findings={}) for key in ids})
            scans[name] = dict(scanned=len(ids), targets=ids, complete=True, critical=0, high=0, record=record)
        checkpoints = {}
        for name in ("backup", "restore", "upgrade", "rollback"):
            snapshots = {}
            item = dict(isolated=True)
            for kind in SNAPSHOTS:
                tokens = [kind + "-1", kind + "-2"]
                snapshots[kind] = dict(before=tokens, after=list(tokens))
                item[kind] = dict(before=h(tokens), after=h(tokens), items=len(tokens))
            item["record"] = self.receipt("recovery", name, tool="unit", isolated=True, snapshots=snapshots)
            checkpoints[name] = item
        contracts = {}
        for name in ("api", "cli", "clients", "storage", "events"):
            cases = {"fixture":dict(before="input", after="output", result="compatible", detail="Fixture comparison")}
            comparison = self.receipt("comparison", name, tool="unit", cases=cases)
            contracts[name] = dict(before=h({"fixture":"input"}), after=h({"fixture":"output"}),
                                   regressions=0, compared=1, comparison=comparison, required=["fixture"])
        self.reports = dict(
            provenance=dict(entries=entries),
            sbom=dict(bom=sbom, schemaValidated=True, validation=validation),
            acceptance=dict(outcomes=outcomes),
            coverage=dict(modules={"test":measured}, inventory=inventory, reviewer=self.doc["reviewers"]["30"]),
            performance=dict(measurements=samples),
            security=dict(scans=scans),
            licenses=dict(sbom=h(sbom), components=rights),
            migration=dict(checkpoints=checkpoints),
            quality=dict(overallTenths=95,reviewer=self.doc["reviewers"]["30"],
                         modules={"test":dict(scoreTenths=95,rubric=rubric,rationale="unit test")}),
            compatibility=dict(contracts=contracts),
            repositories=dict(inventory={d.REPO:dict(files=1,ledger=h(entries),unverified=0,inherited=0,
                                                     commit=self.local["commit"])}),
            artifacts=dict(items=release,checksums=checksums,manifest=self.release["sha256"],
                           version=self.release["version"]))
        for name in self.reports:
            self.replace_report(name)
        self.doc["files"]["src/component.cs"]["evidence"] = self.doc["reports"]["provenance"]
        plan = evidence.signed_plan(self.doc, plans, self.reports)
        self.enterContext(fixture_environment(GHAYL_REVIEW_POLICY_SHA256=h(plan)))

    def record(self, kind, key, **fields):
        return dict(evidence.subject(self.doc), schema="ghayl."+kind+".v2", name=key, **fields)

    def receipt(self, kind, key, **fields):
        return self.attach(self.record(kind, key, **fields))

    def attach(self, data):
        raw = evidence.canonical(data)
        h = hashlib.sha256(raw).hexdigest()
        self.doc["attachments"][h] = encode(raw)
        return h

    def replace_report(self, name):
        self.doc["attachments"].pop(self.doc["reports"][name], None)
        self.doc["reports"][name] = self.attach(self.record("report",name,**self.reports[name]))

    def envelope(self):
        raw=json.dumps(self.doc,sort_keys=True).encode()
        (self.root/"test-data").write_bytes(raw)
        signatures={k:encode(subprocess.check_output(["openssl","pkeyutl","-sign","-rawin",
                    "-inkey",str(self.root/k),"-in",str(self.root/"test-data")])) for k in self.trust}
        return {"payload":encode(raw),"signatures":signatures}

    def check(self,bundle,approval=None):
        return d.decide(self.local,self.files,bundle,self.trust,approval)[0]


class EvidenceTests(PilotFixture):
    def test_signed_placeholder_bytes_do_not_certify(self):
        raw = b"no measurements"
        h = hashlib.sha256(raw).hexdigest()
        self.doc["attachments"] = {h:encode(raw)}
        for k in self.doc["reports"]:
            self.doc["reports"][k] = h
        for entry in self.doc["checks"].values():
            entry["evidence"] = h
        self.doc["files"]["src/component.cs"]["evidence"] = h
        self.assertEqual(self.check(self.envelope()), d.UNKNOWN)

    def test_expired_plan_cannot_authorize_new_ownership_or_cases(self):
        with fixture_environment(GHAYL_REVIEW_POLICY_SHA256=""):
            with self.assertRaises(d.Incomplete):
                d.review(self.doc,self.local,self.files)
        file = self.doc["files"]["src/component.cs"]
        file["contributors"].append(self.doc["reviewers"]["04"])
        with self.assertRaisesRegex(d.Incomplete, "author on committee"):
            d.review(self.doc,self.local,self.files)
        file["contributors"][-1] = "other"
        with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
            d.review(self.doc,self.local,self.files)

    def test_measurements_cannot_be_replayed_across_scopes(self):
        self.doc["reports"]["performance"] = self.doc["reports"]["security"]
        with self.assertRaises(d.Incomplete):
            d.review(self.doc,self.local,self.files)
        self.replace_report("performance")
        self.doc["reports"]["security"] = self.attach(self.record("report", "security",
                                                                    **self.reports["security"]))
        check = self.doc["checks"]["identity"]
        old = d.strict_json(base64.b64decode(self.doc["attachments"].pop(check["evidence"])))
        old["commit"] = "f"*40
        check["evidence"] = self.attach(old)
        with self.assertRaisesRegex(d.Incomplete, "subject"):
            d.review(self.doc,self.local,self.files)

    def test_one_result_cannot_satisfy_a_changed_acceptance_plan(self):
        check = self.doc["checks"]["docker"]
        row = d.strict_json(base64.b64decode(self.doc["attachments"].pop(check["evidence"])))
        row["cases"]["other"] = row["cases"].pop("case")
        check["evidence"] = self.attach(row)
        self.reports["acceptance"]["outcomes"]["docker"]["receipt"] = check["evidence"]
        self.replace_report("acceptance")
        with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
            d.review(self.doc,self.local,self.files)

    def test_security_licenses_performance_and_rollback_fail_closed(self):
        for kind,path,value in (
            ("security", ("scans","transitive","high"), 1),
            ("licenses", ("components","library","noticesPreserved"), False),
            ("performance", ("measurements","memory","observed"), 5),
            ("performance", ("measurements","throughput","observed"), 3),
            ("migration", ("checkpoints","rollback","permissions","after"), "5"*64),
            ("compatibility", ("contracts","api","regressions"), 1),
            ("repositories", ("inventory",d.REPO,"inherited"), 1),
        ):
            with self.subTest(kind=kind, field=path[-1]):
                ref=self.reports[kind]
                for key in path[:-1]:
                    ref=ref[key]
                original=ref[path[-1]]
                ref[path[-1]]=value
                self.replace_report(kind)
                with self.assertRaises(d.Failed):
                    d.review(self.doc,self.local,self.files)
                ref[path[-1]]=original
                self.replace_report(kind)

    def test_sbom_graph_requires_a_complete_reachable_inventory(self):
        self.reports["sbom"]["bom"]["dependencies"][0]["dependsOn"]=[]
        self.replace_report("sbom")
        with self.assertRaisesRegex(d.Incomplete,"unreachable"):
            d.review(self.doc,self.local,self.files)

    def test_coverage_cannot_hide_an_unmeasured_component(self):
        self.reports["coverage"]["modules"]["test"]["unmeasured"] = 1
        self.replace_report("coverage")
        with self.assertRaisesRegex(d.Incomplete,"unmeasured"):
            d.review(self.doc,self.local,self.files)

    def test_container_must_be_in_the_reviewed_artifact_inventory(self):
        approval = dict(self.release,api="sha256:"+"a"*64,migrator="sha256:"+"b"*64)
        self.doc["ownerApproval"]=approval
        self.assertEqual(self.check(self.envelope(),approval),d.UNKNOWN)

    def test_disallow_invalid_numbers(self):
        for value in ("1e999","-1e999"):
            with self.assertRaises(d.Incomplete):
                d.strict_json(value)

    def test_signatures_and_release_binding(self):
        bundle=self.envelope()
        self.assertEqual(self.check(bundle),d.VERIFIED)
        self.assertEqual(self.check(bundle,self.release),d.VERIFIED)
        self.assertEqual(self.check(bundle,dict(self.release,version="2.1.0")),d.REJECTED)
        del bundle["signatures"]["owner"]
        self.assertEqual(self.check(bundle,self.release),d.UNKNOWN)
        self.assertEqual(self.check(bundle),d.UNKNOWN)
        del bundle["signatures"]["04"]
        self.assertEqual(self.check(bundle),d.UNKNOWN)

    def test_owner_cannot_replace_or_duplicate_a_panel_member(self):
        bundle = self.envelope()
        keys = dict(self.trust, owner=self.trust["30"])
        bundle["signatures"]["owner"] = bundle["signatures"]["30"]
        for intent in (None, self.release):
            status, _ = d.decide(self.local, self.files, bundle, keys, intent)
            self.assertEqual(status, d.UNKNOWN)

    def test_review_mode_requires_owner_approval_for_this_artifact_set(self):
        for field, value in (("commit", "c"*40), ("version", "2.9.0"), ("sha256", "1"*64),
                             ("api", "sha256:"+"a"*64), ("migrator", False), ("extra", "ignored")):
            with self.subTest(field=field):
                self.doc["ownerApproval"] = {**self.release, field:value}
                self.assertNotEqual(self.check(self.envelope()), d.VERIFIED)
        del self.doc["ownerApproval"]
        self.assertEqual(self.check(self.envelope()), d.UNKNOWN)

    def test_committee_rejection_needs_no_owner_countersignature(self):
        self.doc["decision"] = d.REJECTED
        del self.doc["ownerApproval"]
        bundle = self.envelope()
        del bundle["signatures"]["owner"]
        for intent in (None, self.release):
            self.assertEqual(self.check(bundle, intent), d.REJECTED)

    def test_no_self_attestation_or_repeated_key(self):
        bundle=self.envelope()
        keys=dict(self.trust)
        keys["20"]=keys["04"]
        bundle["signatures"]["20"]=bundle["signatures"]["04"]
        self.assertEqual(d.decide(self.local,self.files,bundle,keys)[0],d.UNKNOWN)
        self.doc["files"]["src/component.cs"]["author"]=self.doc["reviewers"]["20"]
        with self.assertRaises(d.Incomplete): d.review(self.doc,self.local,self.files)

    def test_alteration_and_stale_commit(self):
        bundle=self.envelope()
        self.local["commit"]="d"*40
        self.assertEqual(self.check(bundle),d.UNKNOWN)
        self.local["commit"]=self.doc["commit"]
        bundle["payload"]=encode(b'{"decision":"VERIFIED INDEPENDENT"}')
        self.assertEqual(self.check(bundle),d.UNKNOWN)

    def test_unresolved_or_absent_comparisons_override_a_signed_bundle(self):
        for key, value in (("pendingComparisons", [{"path":"src/area/handler.cs"}]),
                           ("comparisonControls", 0), ("pendingComparisons", None)):
            with self.subTest(key=key, value=value), patch.dict(self.local, {key:value}):
                self.assertEqual(self.check(self.envelope()), d.UNKNOWN)
        for key in ("comparisonControls", "pendingComparisons"):
            with patch.dict(self.local):
                self.local.pop(key)
                self.assertEqual(self.check(self.envelope()), d.UNKNOWN)

    def test_missing_or_adverse_local_evidence(self):
        self.assertEqual(self.check(None),d.UNKNOWN)
        for k in ("operational","violations","inherited"):
            self.local[k]=["blocked"]
            self.assertEqual(self.check(None),d.REJECTED)
            self.local[k]=[]

    def test_each_mandatory_result(self):
        for k in d.CHECKS:
            doc=copy.deepcopy(self.doc)
            doc["checks"][k]["result"]="fail"
            with self.assertRaises(d.Failed):d.review(doc,self.local,self.files)
            del doc["checks"][k]
            with self.assertRaises(KeyError):d.review(doc,self.local,self.files)
        for k in d.ZERO:
            doc=copy.deepcopy(self.doc)
            doc["counts"][k]=1
            with self.assertRaises(d.Failed):d.review(doc,self.local,self.files)
            doc["counts"][k]=False
            with self.assertRaises(d.Incomplete):d.review(doc,self.local,self.files)

    def test_inventory_hashes_and_thresholds(self):
        for field,bad in (("organizationComplete",False),("files",{}),("attachments",{}),
                          ("qualityTenths",94),("modules",{}),("references",[]),
                          ("expiresAt","1999-12-31T00:00:00Z")):
            with self.assertRaises(ValueError):d.review(dict(self.doc,**{field:bad}),self.local,self.files)
        self.doc["modules"]["test"]["covered"]=8
        with self.assertRaises(d.Failed):d.review(self.doc,self.local,self.files)
        self.doc["modules"]["test"]["lines"]=0
        with self.assertRaises(d.Incomplete):d.review(self.doc,self.local,self.files)

    def test_deny_ambiguous_json(self):
        for data in ('{"a":1,"a":2}','{"a":NaN}','{"a":Infinity}'):
            with self.assertRaises(d.Incomplete):d.strict_json(data)

    def test_missing_organization_and_mislabelled_runtime(self):
        with fixture_environment(GHAYL_REPOSITORY_SET_SHA256=""):
            with self.assertRaises(d.Incomplete):d.review(self.doc,self.local,self.files)
        self.doc["files"]["src/component.cs"]["origin"]="history"
        with self.assertRaises(d.Incomplete):d.review(self.doc,self.local,self.files)


if __name__=="__main__":
    unittest.main()
