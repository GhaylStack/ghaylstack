#!/usr/bin/env bash
set -euo pipefail
tmp=$(mktemp -d)
trap 'if [[ -n "${pid:-}" ]]; then kill "$pid" 2>/dev/null || true; fi; rm -rf "$tmp"' EXIT
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=localhost \
  -addext subjectAltName=IP:127.0.0.1 -keyout "$tmp/key.pem" -out "$tmp/cert.pem" 2>/dev/null
export SSL_CERT_FILE="$tmp/cert.pem"
export GHAYL_TEST_PDF_URL=https://127.0.0.1:18443/pdf
export GHAYL_TEST_PDF_TOKEN=$(openssl rand -hex 32)
PdfWorker__Token="$GHAYL_TEST_PDF_TOKEN" ASPNETCORE_URLS=https://127.0.0.1:18443 \
  Kestrel__Certificates__Default__Path="$tmp/cert.pem" Kestrel__Certificates__Default__KeyPath="$tmp/key.pem" \
  dotnet src/Host/GhaylStack.PdfWorker/bin/Release/net11.0/GhaylStack.PdfWorker.dll &
pid=$!
for i in {1..30}; do
  code=$(curl -s --cacert "$tmp/cert.pem" -o /dev/null -w '%{http_code}' -d test "$GHAYL_TEST_PDF_URL" || true)
  [[ "$code" == 401 ]] && break
  sleep 1
done
[[ "$code" == 401 ]]
dotnet test src/Tests/Billing.Tests -c Release --no-build --filter 'FullyQualifiedName~InvoicePdfRendererTests.Render_Should'
curl -fsS --cacert "$tmp/cert.pem" -H "Authorization: Bearer $GHAYL_TEST_PDF_TOKEN" \
  -H 'Content-Type: text/html' --data '<html dir="rtl"><head></head><body>تقرير غَيْل 42</body></html>' \
  "$GHAYL_TEST_PDF_URL" -o "$tmp/report.pdf"
[[ "$(head -c5 "$tmp/report.pdf")" == '%PDF-' ]]
