param(
  [Parameter(Mandatory)][string]$Feed,
  [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.1.0'
)

$ErrorActionPreference = 'Stop'
$revision = git rev-parse HEAD
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Packing local-only candidate $Version from $revision"
python templates/manifest.py --check
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$properties = @("-p:Version=$Version", "-p:PackageVersion=$Version", "-p:AssemblyVersion=$Version.0",
                "-p:FileVersion=$Version.0", "-p:RepositoryCommit=$revision")
foreach ($project in @('src/Tools/CLI/GhaylStack.CLI.csproj', 'templates/GhaylStack.NET.StarterKit.csproj')) {
  dotnet pack $project -c Release -warnaserror @properties -o $Feed
  if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
