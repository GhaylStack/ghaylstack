#!/usr/bin/env bash
# Run against a directory containing the packed CLI and template.
set -euo pipefail
feed=$(cd "$1" && pwd)
root=$(mktemp -d)
trap 'rm -rf "$root"' EXIT
cd "$root"
export DOTNET_CLI_HOME="$root/home" NUGET_PACKAGES="$root/packages" PATH="$root/bin:$PATH"
printf '<configuration><packageSources><clear/><add key="packages" value="%s"/></packageSources></configuration>' "$feed" >NuGet.Config
dotnet tool install GhaylStack.CLI --tool-path "$root/bin" --version 1.0.0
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
if g new Trial --skip-install --git false; then exit 1; fi
g new MobileApp --mobile --skip-install --git false
test -d MobileApp/clients/mobile
g new Minimal --no-frontend --no-aspire --git false -o "Custom folder"
test -f "Custom folder/src/Minimal.slnx"
test ! -d "Custom folder/src/Host/Minimal.AppHost"
test ! -d "Custom folder/clients/admin"
g info
