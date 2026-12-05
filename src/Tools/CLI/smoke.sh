#!/usr/bin/env bash
# Verify the packed CLI and source-owned template from a clean consumer folder.
set -euo pipefail

feed="$(cd "$1" && pwd)"
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
cd "$root"
mkdir -p "$root/home" "$root/bin"

export DOTNET_CLI_HOME="$root/home"
export NUGET_PACKAGES="$root/packages"
export PATH="$root/bin:$PATH"

cat > NuGet.Config <<'XML'
<configuration>
  <packageSources>
    <clear />
    <add key="packages" value="__LOCAL_FEED__" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
XML
sed -i "s|__LOCAL_FEED__|$feed|" NuGet.Config

cli_package="$(find "$feed" -maxdepth 1 -type f -name 'GhaylStack.CLI.*.nupkg' ! -name '*.symbols.nupkg' -print -quit)"
template_package="$(find "$feed" -maxdepth 1 -type f -name 'GhaylStack.NET.StarterKit.*.nupkg' ! -name '*.symbols.nupkg' -print -quit)"
test -n "$cli_package" && test -n "$template_package"
cli_version="$(basename "$cli_package" | sed 's/^GhaylStack.CLI\.//; s/\.nupkg$//')"

dotnet tool install GhaylStack.CLI --tool-path "$root/bin" --version "$cli_version" --add-source "$feed"
dotnet new install "$template_package"
g --version

g new Trial --dry-run
test ! -e Trial

g new Trial --skip-install --git false
test -f Trial/src/Trial.slnx
test -d Trial/clients/admin
test -d Trial/clients/dashboard
test ! -d Trial/clients/mobile
test -f Trial/LICENSE
test -f Trial/START-HERE.md
test -f Trial/deploy/docker/.env
grep -q '^GHAYL_API_URL=http://localhost:8080$' Trial/deploy/docker/.env
grep -q '^GHAYL_ADMIN_URL=http://localhost:8081$' Trial/deploy/docker/.env
grep -q '^GHAYL_DASHBOARD_URL=http://localhost:8082$' Trial/deploy/docker/.env
grep -q '^GHAYL_S3_PUBLIC_URL=http://localhost:9000$' Trial/deploy/docker/.env
if grep -q '^FSH_API_URL=' Trial/deploy/docker/.env; then
  echo "Unexpected legacy environment key in generated project" >&2
  exit 1
fi

if g new Trial --skip-install --git false; then
  echo "CLI unexpectedly allowed an existing nonempty destination" >&2
  exit 1
fi

g new MobileApp --mobile --skip-install --git false
test -d MobileApp/clients/mobile

g new Minimal --no-frontend --no-aspire --git false -o "Custom folder"
test -f "Custom folder/src/Minimal.slnx"
test ! -d "Custom folder/src/Host/Minimal.AppHost"
test ! -d "Custom folder/clients/admin"

g info
