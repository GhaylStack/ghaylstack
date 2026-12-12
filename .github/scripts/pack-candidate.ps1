param(
  [Parameter(Mandatory)][string]$Feed,
  [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.1.0'
)

$ErrorActionPreference = 'Stop'
$revision = git rev-parse HEAD
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$repository = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$repository = [IO.Path]::GetFullPath($repository)
Write-Host "Packing local-only candidate $Version from $revision"
python templates/manifest.py --check
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$properties = @("-p:Version=$Version", "-p:PackageVersion=$Version", "-p:AssemblyVersion=$Version.0",
                "-p:FileVersion=$Version.0", "-p:RepositoryCommit=$revision",
                "-p:ContinuousIntegrationBuild=true", "-p:PathMap=$repository=/_/")
foreach ($project in @('src/Tools/CLI/GhaylStack.CLI.csproj', 'templates/GhaylStack.NET.StarterKit.csproj')) {
  dotnet pack $project -c Release -warnaserror @properties -o $Feed
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

python .github/scripts/verify-cli-symbols.py (Join-Path $Feed "GhaylStack.CLI.$Version.nupkg")
exit $LASTEXITCODE
