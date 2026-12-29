"""Exercise both the production verifier and its negative paths using ephemeral test-only keys."""
import base64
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

import decision as d
import scan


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


class EvidenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = Path(cls.temp.name)
        cls.trust = {}
        for role in (*d.ROLES,"owner"):
            key = str(cls.root / role)
            subprocess.run(["openssl","genpkey","-algorithm","ed25519","-out",key],check=True)
            cls.trust[role]=encode(subprocess.check_output(["openssl","pkey","-in",key,"-pubout","-outform","DER"]))

    def setUp(self):
        scope=hashlib.sha256((d.REPO+"\n").encode()).hexdigest()
        self.enterContext(patch.dict(os.environ, GHAYL_REPOSITORY_SET_SHA256=scope))
        self.local=dict(inherited=[],operational=[],violations=[],commit="a"*40,tree="b"*40)
        self.files={"src/component.cs":{"oid":"c"*40,"mode":"100644"}}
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

    def envelope(self):
        raw=json.dumps(self.doc,sort_keys=True).encode()
        (self.root/"test-data").write_bytes(raw)
        signatures={k:encode(subprocess.check_output(["openssl","pkeyutl","-sign","-rawin",
                    "-inkey",str(self.root/k),"-in",str(self.root/"test-data")])) for k in self.trust}
        return {"payload":encode(raw),"signatures":signatures}

    def check(self,bundle,approval=None):
        return d.decide(self.local,self.files,bundle,self.trust,approval)[0]

    def test_signatures_and_release_binding(self):
        bundle=self.envelope()
        self.assertEqual(self.check(bundle,self.release),d.VERIFIED)
        self.assertEqual(self.check(bundle,dict(self.release,version="2.1.0")),d.REJECTED)
        del bundle["signatures"]["owner"]
        self.assertEqual(self.check(bundle,self.release),d.UNKNOWN)
        self.assertEqual(self.check(bundle),d.VERIFIED)
        del bundle["signatures"]["04"]
        self.assertEqual(self.check(bundle),d.UNKNOWN)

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
        with patch.dict(os.environ, GHAYL_REPOSITORY_SET_SHA256=""):
            with self.assertRaises(d.Incomplete):d.review(self.doc,self.local,self.files)
        self.doc["files"]["src/component.cs"]["origin"]="history"
        with self.assertRaises(d.Incomplete):d.review(self.doc,self.local,self.files)


if __name__=="__main__":
    unittest.main()
