"""Exercise the managed public/private transition through the fresh isolated edge only."""

import json
import re
import uuid
from urllib.parse import urlsplit

# A scratch PDF with an empty page. URL and credential material travels over stdin.
DOCUMENT = b"%PDF-1.4\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Count 0 /Kids [] >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n"
ROOT = "/api/v1/files"
BUCKET = "/ghaylstack-uploads/"
RAW = "https://s3.localhost"
API = "https://api.localhost"
CA = "/data/caddy/pki/authorities/local/root.crt"
TICKET = "/_ghayl/file"


def check(value):
    if not value:
        raise ValueError("file delivery contract")


def upload_path(address, asset):
    check(isinstance(address, str) and len(address) <= 8192 and address.startswith(RAW + BUCKET))
    check(re.fullmatch(r"[a-zA-Z0-9.:?=&%_+~/\-]+", address))
    parts = urlsplit(address)
    check(parts.netloc == "s3.localhost" and parts.scheme == "https" and parts.query and not parts.fragment)
    check(re.fullmatch(r"/ghaylstack-uploads/(?:public|staging|private)/tenants/root/myfiles/"
                       r"[0-9]{4}/[0-9]{2}/" + asset.hex + r"/delivery[.]pdf", parts.path))
    return parts.path


def exchange(run, edge, verb, path, *, token=None, payload=None, upload=None, origin=False, extra=None, ticket=None):
    check(verb in ("PUT", "POST", "GET", "PATCH", "HEAD"))
    if ticket is not None:
        check(path == TICKET and verb in ("GET", "HEAD") and not origin)
        check(token is None and payload is None and upload is None and isinstance(ticket, str))
        check(re.fullmatch(re.escape(API + TICKET + "?grant=") + r"[A-Za-z0-9_-]{32,3072}", ticket))
    else:
        check(re.fullmatch(r"/[A-Za-z0-9/-]+(?:[.]pdf)?", path) and "//" not in path)
    is_api = path.startswith(ROOT + "/")
    check(is_api == (token is not None) and not (is_api and origin))
    if not is_api and ticket is None:
        check(path.startswith(BUCKET))
    check((verb == "PUT") == (upload is not None))
    host = "s3.localhost" if origin else "api.localhost"
    argv = ["exec", "-i", edge, "curl", "-q", "--silent", "--include", "--http1.1",
            "--noproxy", "*", "--max-time", "15", "--max-filesize", "65536",
            "--resolve", host + ":443:127.0.0.1", "--cacert", CA, "--proto", "=https"]
    argv += ["--head"] if verb == "HEAD" else ["--request", verb]
    data = None
    if extra:
        check(extra in ("Range: bytes=1-8", "If-None-Match: *"))
        argv += ["--header", extra]
    if token is not None:
        check(re.fullmatch(r"[\w-]+\.[\w-]+\.[\w-]+", token, re.ASCII))
        check(re.fullmatch(r"/api/v1/files/(?:upload-url|[0-9a-f-]{36}(?:/(?:finalize|visibility|url))?)", path))
        argv += ["--header", "@-", "--header", "tenant: root"]
        data = ("Authorization: Bearer " + token + "\n").encode()
    if payload is not None:
        check(is_api and verb in ("POST", "PATCH"))
        argv += ["--header", "Content-Type: application/json", "--data-binary", json.dumps(payload)]
    if upload is not None:
        check(origin and data is None and upload.startswith(RAW + path + "?"))
        check(re.fullmatch(r"[a-zA-Z0-9.:?=&%_+~/\-]+", upload))
        data = ('url = "' + upload + '"\n').encode("ascii")
        argv += ["--header", "Content-Type: application/pdf", "--data-binary", DOCUMENT.decode(), "--config", "-"]
    elif ticket is not None:
        data = ('url = "' + ticket + '"\n').encode("ascii")
        argv += ["--config", "-"]
    else:
        argv.append("https://" + host + path)
    raw = run(*argv, data=data, timeout=20)
    head, sep, body = raw.partition(b"\r\n\r\n")
    check(sep)
    status, *headers = head.decode("latin1").split("\r\n")
    fields = {k.lower(): v.strip() for line in headers for k, _, v in [line.partition(":")]}
    return int(status.split()[1]), fields, body


class Delivery:
    def __init__(self, run, edge, login):
        self.run, self.edge, self.login = run, edge, login

    def call(self, verb, path, **kw):
        return exchange(self.run, self.edge, verb, path, **kw)

    def start(self):
        self.token = self.login()
        status, _, body = self.call("POST", ROOT + "/upload-url", token=self.token, payload={
            "ownerType": "MyFiles", "ownerId": None, "fileName": "delivery.pdf",
            "contentType": "application/pdf", "sizeBytes": len(DOCUMENT), "visibility": 0, "category": "Document"})
        check(status == 200)
        dto = json.loads(body)
        self.id = uuid.UUID(dto["fileAssetId"])
        self.path = ROOT + "/" + str(self.id)
        self.upload = dto["uploadUrl"]
        self.physical = upload_path(self.upload, self.id)
        self.public = re.sub(r"^/ghaylstack-uploads/(?:staging|private)/", BUCKET + "public/", self.physical)
        check({k.lower(): v for k,v in dto["requiredHeaders"].items()} == {"content-type": "application/pdf"})

    def transfer(self):
        status, _, _ = self.call("PUT", self.physical, origin=True, upload=self.upload)
        check(status in (200, 204))

    def raw_private(self):
        for key in {self.physical, self.public}:
            for method in ("GET", "HEAD"):
                status, _, body = self.call(method, key, origin=True)
                check(status in (403, 404) and DOCUMENT not in body)

    def denied(self):
        for verb, header in (("GET", None), ("HEAD", None), ("GET", "Range: bytes=1-8"), ("GET", "If-None-Match: *")):
            status, fields, content = self.call(verb, self.public, extra=header)
            check(status == 404 and not content and "no-store" in fields.get("cache-control", ""))
            check(not {"etag", "location", "content-disposition", "content-range", "last-modified"} & fields.keys())

    def finalize(self):
        code, _, _ = self.call("POST", self.path + "/finalize", token=self.token)
        check(200 <= code < 300)
        code, _, body = self.call("GET", self.path, token=self.token)
        check(code == 200 and json.loads(body)["publicUrl"] == API + self.public)

    def positive(self):
        code, fields, body = self.call("GET", self.public)
        check(code == 200 and body == DOCUMENT and "no-store" in fields.get("cache-control", ""))
        code, fields, body = self.call("HEAD", self.public)
        check(code == 200 and not body and int(fields["content-length"]) == len(DOCUMENT))
        code, fields, body = self.call("GET", self.public, extra="Range: bytes=1-8")
        check(code == 206 and body == DOCUMENT[1:9] and fields["content-range"] == f"bytes 1-8/{len(DOCUMENT)}")

    def authorized_link(self):
        code, _, body = self.call("GET", self.path + "/url", token=self.token)
        check(code == 200)
        ticket = json.loads(body)["url"]
        for method, header in (("GET", None), ("HEAD", None), ("GET", "Range: bytes=1-8")):
            code, fields, content = self.call(method, TICKET, ticket=ticket, extra=header)
            check(code == (206 if header else 200))
            check("no-store" in fields.get("cache-control", "") and "location" not in fields)
            check(fields.get("referrer-policy") == "no-referrer")
            check(content == (b"" if method == "HEAD" else DOCUMENT[1:9] if header else DOCUMENT))
            expected = 8 if header else len(DOCUMENT)
            check(int(fields["content-length"]) == expected)
        self.ticket = ticket

    def stale_link(self):
        for method, header in (("GET", None), ("HEAD", None), ("GET", "Range: bytes=1-8")):
            code, fields, body = self.call(method, TICKET, ticket=self.ticket, extra=header)
            check(code == 404 and not body and "no-store" in fields.get("cache-control", ""))
            check(not {"etag", "location", "content-disposition", "content-range", "last-modified"} & fields.keys())

    def privatize(self):
        code, _, body = self.call("PATCH", self.path + "/visibility", token=self.token, payload={"visibility":1})
        check(code == 200 and json.loads(body).get("publicUrl") is None)
        private = self.public.replace("/public/", "/private/", 1)
        status, _, body = self.call("GET", private, origin=True)
        check(status in (403, 404) and DOCUMENT not in body)

    def cases(self):
        yield "file-mint", self.start
        yield "file-signed-transfer", self.transfer
        yield "file-origin-denies-pending", self.raw_private
        yield "file-gateway-denies-pending", self.denied
        yield "file-finalize", self.finalize
        yield "file-origin-denies-public", self.raw_private
        yield "file-gateway-reads", self.positive
        yield "file-grant-reads", self.authorized_link
        yield "file-privatize", self.privatize
        yield "file-origin-denies-private", self.raw_private
        yield "file-gateway-revoked", self.denied
        yield "file-grant-revoked", self.stale_link
        yield "file-private-grant-reads", self.authorized_link
