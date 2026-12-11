param([Parameter(Mandatory=$true)][string]$Checkout,[Parameter(Mandatory=$true)][string]$Revision)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath $Checkout).Path
if($Revision -notmatch '^[a-f0-9]{40}$'){throw 'Require a full approved SHA'}
$head=git --no-optional-locks -C $repo rev-parse HEAD
if($LASTEXITCODE -ne 0 -or $head -ne $Revision){throw 'Checkout revision mismatch'}
$dirty=git --no-optional-locks -C $repo status --porcelain
if($LASTEXITCODE -ne 0 -or $dirty){throw 'Expected clean checkout'}
$m=Join-Path $repo 'src/Host/GhaylStack.DbMigrator/bin/Release/net11.0'
$t=Join-Path $repo 'src/Tests/Integration.Tests/bin/Release/net11.0'
$rows=@()
foreach($pair in @(@($m,'GhaylStack.DbMigrator.dll'),@($t,'Integration.Tests.dll'))){
  $dir=$pair[0]
  if(!(Test-Path -LiteralPath (Join-Path $dir $pair[1]))){throw "Missing $($pair[1])"}
  foreach($file in (Get-ChildItem -LiteralPath $dir -File|Where-Object { $_.Name -like 'GhaylStack.*.dll' -or $_.Name -eq 'Integration.Tests.dll' })){
    $version=$file.VersionInfo.ProductVersion
    if(!$version -or !$version.Contains($Revision)){throw "Assembly source mismatch $($file.Name)"}
    $rows+=[ordered]@{name=$file.Name;output=$pair[1];version=$version;sha256=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()}
  }
}
$binding=[ordered]@{checkout=$repo;revision=$Revision;clean=$true;migrator_sha256=(Get-FileHash -LiteralPath (Join-Path $m 'GhaylStack.DbMigrator.dll')).Hash.ToLowerInvariant();assemblies=$rows}
$file=Join-Path $PSScriptRoot 'binding.json'
if(Test-Path -LiteralPath $file){throw 'Binding already exists'}
[IO.File]::WriteAllText($file,($binding|ConvertTo-Json -Depth 5)+"`n",[Text.UTF8Encoding]::new($false))
Write-Output "Verified $($rows.Count) exact source assembly identities for $Revision"
