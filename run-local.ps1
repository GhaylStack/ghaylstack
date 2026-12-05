# GhaylStack — one-command local Windows startup.
# PowerShell 5.1+; all environment and PATH changes stay in this process and its children.
[CmdletBinding()]
param(
    [switch]$TrustDevCertificate,
    [switch]$WebHttps,
    [switch]$ForceNpmInstall,
    [switch]$CheckOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Stop-Startup([string]$english, [string]$arabic) {
    [Console]::Error.WriteLine("ERROR: $english")
    [Console]::Error.WriteLine("خطأ: $arabic")
    exit 1
}

function Require-Executable([string]$name, [string]$hint) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
        Stop-Startup "$name was not found. $hint" "الأداة $name غير موجودة. $hint"
    }
}

if ($env:OS -ne 'Windows_NT') {
    Stop-Startup 'This launcher requires Windows. Use the README commands on other systems.' 'هذا المشغّل مخصص لويندوز؛ استخدم أوامر README في الأنظمة الأخرى.'
}

Set-Location -LiteralPath $root
$hostParent = Join-Path $root 'src\Host'
if (-not (Test-Path -LiteralPath $hostParent -PathType Container)) {
    Stop-Startup 'No src/Host folder. Run from the GhaylStack source or a generated Aspire project.' 'لم يُعثر على src/Host؛ شغّل السكربت من المشروع الصحيح.'
}
$preferred = Join-Path $hostParent 'GhaylStack.AppHost'
if (Test-Path -LiteralPath $preferred -PathType Container) {
    $appHostPath = $preferred
} else {
    $hosts = @(Get-ChildItem -LiteralPath $hostParent -Filter '*.AppHost' -Directory)
    if ($hosts.Count -ne 1) {
        Stop-Startup 'Cannot find one AppHost project (maybe generated without --aspire). Check src/Host.' 'لم يُعثر على مشروع Aspire واحد. راجع src/Host وخيارات توليد المشروع.'
    }
    $appHostPath = $hosts[0].FullName
}
Require-Executable 'dotnet.exe' 'Install the .NET 11 SDK.'
Require-Executable 'node.exe' 'Install Node.js 22.13+ or 20.19+.'
Require-Executable 'npm.cmd' 'Install npm with Node.js.'

$sdkList = @(& dotnet --list-sdks)
if ($LASTEXITCODE -ne 0 -or -not ($sdkList | Where-Object { $_ -match '^11\.' })) {
    Stop-Startup '.NET 11 SDK is required (run dotnet --list-sdks).' 'يلزم تثبيت .NET 11 SDK؛ افحص dotnet --list-sdks.'
}

$nodeVersion = (& node --version | Out-String).Trim()
$nodeMatch = [regex]::Match($nodeVersion, '^v(\d+)\.(\d+)')
if (-not $nodeMatch.Success) {
    Stop-Startup "Cannot read Node.js version: $nodeVersion" "تعذّر قراءة إصدار Node.js: $nodeVersion"
}
$major = [int]$nodeMatch.Groups[1].Value
$minor = [int]$nodeMatch.Groups[2].Value
if (-not (($major -eq 20 -and $minor -ge 19) -or ($major -eq 22 -and $minor -ge 13) -or $major -ge 23)) {
    Stop-Startup "Unsupported Node.js $nodeVersion. Install 22.13+ (LTS recommended)." "إصدار Node.js $nodeVersion غير مدعوم؛ ثبّت 22.13 أو أحدث من LTS."
}

# Docker Desktop's CLI is sometimes installed but absent from the user's PATH.
if (-not (Get-Command 'docker.exe' -ErrorAction SilentlyContinue)) {
    $candidates = @(
        (Join-Path $env:ProgramFiles 'Docker\Docker\resources\bin'),
        (Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop\resources\bin'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Docker\Docker\resources\bin')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath (Join-Path $candidate 'docker.exe') -PathType Leaf) {
            $env:PATH = "$candidate;$env:PATH"
            Write-Host "[OK] Docker CLI added to PATH for this session: $candidate"
            break
        }
    }
}
if (-not (Get-Command 'docker.exe' -ErrorAction SilentlyContinue)) {
    Stop-Startup 'Docker CLI not found. Install Docker Desktop, then restart this terminal.' 'لم يُعثر على Docker؛ ثبّت Docker Desktop ثم افتح نافذة أوامر جديدة.'
}

# A discovered docker.exe does not mean the daemon is running.
$dockerInfoFailed = $false
$dockerOs = ''
try {
    $dockerOs = & docker.exe info --format '{{.OSType}}' 2>$null
    if ($LASTEXITCODE -ne 0) { $dockerInfoFailed = $true }
} catch {
    # Windows PowerShell 5.1 can treat native command stderr as a terminating error.
    $dockerInfoFailed = $true
}
if ($dockerInfoFailed) {
    Stop-Startup 'Docker daemon is not running. Start Docker Desktop and enable Linux containers.' 'محرك Docker متوقف؛ افتح Docker Desktop وشغّل حاويات Linux.'
}
if (($dockerOs | Out-String).Trim() -ne 'linux') {
    Stop-Startup 'Switch Docker Desktop to Linux containers (not Windows containers).' 'غيّر Docker Desktop إلى وضع حاويات Linux بدل Windows.'
}

Write-Host "[OK] .NET 11 SDK / Node.js $nodeVersion / npm / Docker Linux engine"

# Detect occupied Aspire dashboard and frontend ports before any installs or startup.
$requiredPorts = New-Object 'System.Collections.Generic.HashSet[int]'
foreach ($client in @('admin', 'dashboard')) {
    if (Test-Path -LiteralPath (Join-Path $root "clients\$client") -PathType Container) {
        if ($client -eq 'admin') { [void]$requiredPorts.Add(5173) }
        if ($client -eq 'dashboard') { [void]$requiredPorts.Add(5174) }
    }
}
$launchSettingsPath = Join-Path $appHostPath 'Properties\launchSettings.json'
if (-not (Test-Path -LiteralPath $launchSettingsPath -PathType Leaf)) {
    Stop-Startup 'Missing AppHost HTTPS launch settings; cannot check ports.' 'تعذّر العثور على إعدادات تشغيل Aspire.'
}
try {
    $httpsProfile = (Get-Content -LiteralPath $launchSettingsPath -Raw | ConvertFrom-Json).profiles.https
    if ($null -eq $httpsProfile) { throw 'Missing https profile' }
    $endpointUrls = @($httpsProfile.applicationUrl -split ';')
    foreach ($item in $httpsProfile.environmentVariables.PSObject.Properties) {
        if ($item.Name.StartsWith('ASPIRE_') -and $item.Name.EndsWith('_ENDPOINT_URL')) {
            $endpointUrls += [string]$item.Value
        }
    }
    foreach ($address in $endpointUrls) {
        if ([string]::IsNullOrWhiteSpace($address)) { continue }
        $uri = New-Object System.Uri($address)
        if ($uri.IsAbsoluteUri -and $uri.Port -gt 0) { [void]$requiredPorts.Add($uri.Port) }
    }
} catch {
    Stop-Startup 'Cannot read HTTPS AppHost endpoints to check ports.' 'تعذّر قراءة منافذ Aspire من إعدادات التشغيل.'
}

$busyPorts = @()
if (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue) {
    foreach ($port in ($requiredPorts | Sort-Object)) {
        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
        foreach ($ownerPid in @($listeners | Select-Object -ExpandProperty OwningProcess -Unique)) {
            $ownerProcess = Get-Process -Id $ownerPid -ErrorAction SilentlyContinue
            $ownerName = if ($null -ne $ownerProcess) { $ownerProcess.ProcessName } else { 'unknown' }
            Write-Warning "Port $port is used by $ownerName (PID $ownerPid) / المنفذ مستخدم"
            $busyPorts += $port
        }
    }
}
if ($busyPorts.Count -gt 0) {
    Stop-Startup 'Required ports are occupied. Verify the listed process IDs, stop the conflicting application, then retry.' 'منافذ التشغيل مستخدمة. تحقق من العملية المشغّلة وأوقف المشروع المتعارض ثم أعد المحاولة.'
}

if ($CheckOnly) {
    Write-Host 'Checks passed. No dependencies installed and no services started.'
    exit 0
}

$certificateTrusted = $false
try {
    & dotnet dev-certs https --check --trust 2>$null | Out-Null
    $certificateTrusted = $LASTEXITCODE -eq 0
} catch {
    $certificateTrusted = $false
}
if (-not $certificateTrusted) {
    if ($TrustDevCertificate) {
        & dotnet dev-certs https --trust
        if ($LASTEXITCODE -ne 0) {
            Stop-Startup 'Could not trust the ASP.NET Core development certificate.' 'تعذّر توثيق شهادة HTTPS الخاصة بالتطوير.'
        }
    } else {
        Write-Warning 'HTTPS certificate is not trusted. Re-run with -TrustDevCertificate (or dotnet dev-certs https --trust).'
    }
}

$env:GHAYL_WEB_HTTPS = if ($WebHttps) { 'true' } else { 'false' }
if ($WebHttps) {
    # Export an encrypted developer PFX for Vite; no plaintext PEM private key in the repository.
    $certDir = Join-Path $env:LOCALAPPDATA 'GhaylStack\dev-certs'
    New-Item -ItemType Directory -Path $certDir -Force | Out-Null
    $certPath = Join-Path $certDir 'localhost.pfx'
    if (Test-Path -LiteralPath $certPath) {
        Remove-Item -LiteralPath $certPath -Force
    }
    $randomBytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($randomBytes) } finally { $random.Dispose() }
    $password = [Convert]::ToBase64String($randomBytes)
    & dotnet dev-certs https --export-path $certPath --password $password
    if ($LASTEXITCODE -ne 0) {
        Stop-Startup 'Could not export an encrypted development certificate for Vite.' 'تعذّر تصدير شهادة تطوير مشفّرة لواجهات Vite.'
    }
    $env:GHAYL_WEB_PFX_PATH = $certPath
    $env:GHAYL_WEB_PFX_PASSWORD = $password
} else {
    Remove-Item Env:\GHAYL_WEB_PFX_PATH -ErrorAction SilentlyContinue
    Remove-Item Env:\GHAYL_WEB_PFX_PASSWORD -ErrorAction SilentlyContinue
}

foreach ($client in @('admin', 'dashboard')) {
    $dir = Join-Path $root "clients\$client"
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) {
        Write-Host "[SKIP] clients/$client is not present in this generated project."
        continue
    }
    if (-not (Test-Path -LiteralPath (Join-Path $dir 'package-lock.json'))) {
        Stop-Startup "Missing clients/$client/package-lock.json." "ملف قفل npm مفقود في clients/$client."
    }

    $lock = Join-Path $dir 'package-lock.json'
    $lockHash = (Get-FileHash -LiteralPath $lock -Algorithm SHA256).Hash
    $marker = Join-Path $dir 'node_modules\.ghaylstack-lock-sha256'
    $viteShim = Join-Path $dir 'node_modules\.bin\vite.cmd'
    $installedHash = if (Test-Path -LiteralPath $marker) {
        (Get-Content -LiteralPath $marker -Raw).Trim()
    } else { '' }
    if ($ForceNpmInstall -or -not (Test-Path -LiteralPath $viteShim) -or $installedHash -ne $lockHash) {
        Write-Host "Installing locked npm dependencies for $client (npm ci) ..."
        & npm.cmd ci --prefix $dir
        if ($LASTEXITCODE -ne 0) {
            Stop-Startup "npm ci failed for $client." "فشل تثبيت حزم npm لواجهة $client."
        }
        [System.IO.File]::WriteAllText($marker, $lockHash)
    } else {
        Write-Host "[OK] $client npm dependencies are current."
    }
}

$scheme = if ($WebHttps) { 'https' } else { 'http' }
Write-Host ''
Write-Host 'GhaylStack local URLs / روابط غَيْل المحلية:'
Write-Host '  Aspire   https://localhost:15888  (may request dashboard token)'
Write-Host "  Admin    $($scheme)://localhost:5173"
Write-Host "  Dashboard $($scheme)://localhost:5174"
Write-Host '  API      Open the HTTPS endpoint shown inside Aspire (usually https://localhost:7030)'
Write-Host '  Ctrl+C   Stop the local AppHost and its managed services'
Write-Host ''
if ($WebHttps) {
    Write-Warning 'Local RustFS presigned HTTP URLs may be blocked as mixed content in HTTPS Vite pages. Use production Caddy for full HTTPS file uploads.'
}
& dotnet run --project $appHostPath --launch-profile https
exit $LASTEXITCODE
) {
            $endpointUrls += [string]$item.Value
        }
    }
    foreach ($address in $endpointUrls) {
        if ([string]::IsNullOrWhiteSpace($address)) { continue }
        $uri = [Uri]$address
        if ($uri.IsAbsoluteUri -and $uri.Port -gt 0) { [void]$requiredPorts.Add($uri.Port) }
    }
} catch {
    Stop-Startup 'Cannot read AppHost HTTPS launch settings to check ports.' 'تعذّر قراءة إعدادات تشغيل Aspire للتحقق من المنافذ.'
}

$busyPorts = @()
if (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue) {
    foreach ($port in ($requiredPorts | Sort-Object)) {
        $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue)
        foreach ($ownerPid in @($listeners | Select-Object -ExpandProperty OwningProcess -Unique)) {
            $ownerProcess = Get-Process -Id $ownerPid -ErrorAction SilentlyContinue
            $ownerName = if ($null -ne $ownerProcess) { $ownerProcess.ProcessName } else { 'unknown' }
            Write-Warning "Port $port is occupied by $ownerName (PID $ownerPid) / المنفذ $port يستخدمه $ownerName"
            $busyPorts += $port
        }
    }
}
if ($busyPorts.Count -gt 0) {
    Stop-Startup 'Required local ports are occupied. Close the other running project after checking its process ID, then retry. To inspect: Get-CimInstance Win32_Process -Filter "ProcessId = <PID>" | Select-Object Name,CommandLine' 'بعض منافذ المشروع مستخدمة. تحقّق من رقم العملية ثم أغلق المشروع الآخر وأعد المحاولة؛ لا توقف عمليات غير معروفة.'
}

if ($CheckOnly) {
    Write-Host 'Checks passed. No dependencies installed and no services started.'
    exit 0
}

$certificateTrusted = $false
try {
    & dotnet dev-certs https --check --trust 2>$null | Out-Null
    $certificateTrusted = $LASTEXITCODE -eq 0
} catch {
    $certificateTrusted = $false
}
if (-not $certificateTrusted) {
    if ($TrustDevCertificate) {
        & dotnet dev-certs https --trust
        if ($LASTEXITCODE -ne 0) {
            Stop-Startup 'Could not trust the ASP.NET Core development certificate.' 'تعذّر توثيق شهادة HTTPS الخاصة بالتطوير.'
        }
    } else {
        Write-Warning 'HTTPS certificate is not trusted. Re-run with -TrustDevCertificate (or dotnet dev-certs https --trust).'
    }
}

$env:GHAYL_WEB_HTTPS = if ($WebHttps) { 'true' } else { 'false' }
if ($WebHttps) {
    # Export an encrypted developer PFX for Vite; no plaintext PEM private key in the repository.
    $certDir = Join-Path $env:LOCALAPPDATA 'GhaylStack\dev-certs'
    New-Item -ItemType Directory -Path $certDir -Force | Out-Null
    $certPath = Join-Path $certDir 'localhost.pfx'
    if (Test-Path -LiteralPath $certPath) {
        Remove-Item -LiteralPath $certPath -Force
    }
    $randomBytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($randomBytes) } finally { $random.Dispose() }
    $password = [Convert]::ToBase64String($randomBytes)
    & dotnet dev-certs https --export-path $certPath --password $password
    if ($LASTEXITCODE -ne 0) {
        Stop-Startup 'Could not export an encrypted development certificate for Vite.' 'تعذّر تصدير شهادة تطوير مشفّرة لواجهات Vite.'
    }
    $env:GHAYL_WEB_PFX_PATH = $certPath
    $env:GHAYL_WEB_PFX_PASSWORD = $password
} else {
    Remove-Item Env:\GHAYL_WEB_PFX_PATH -ErrorAction SilentlyContinue
    Remove-Item Env:\GHAYL_WEB_PFX_PASSWORD -ErrorAction SilentlyContinue
}

foreach ($client in @('admin', 'dashboard')) {
    $dir = Join-Path $root "clients\$client"
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) {
        Write-Host "[SKIP] clients/$client is not present in this generated project."
        continue
    }
    if (-not (Test-Path -LiteralPath (Join-Path $dir 'package-lock.json'))) {
        Stop-Startup "Missing clients/$client/package-lock.json." "ملف قفل npm مفقود في clients/$client."
    }

    $lock = Join-Path $dir 'package-lock.json'
    $lockHash = (Get-FileHash -LiteralPath $lock -Algorithm SHA256).Hash
    $marker = Join-Path $dir 'node_modules\.ghaylstack-lock-sha256'
    $viteShim = Join-Path $dir 'node_modules\.bin\vite.cmd'
    $installedHash = if (Test-Path -LiteralPath $marker) {
        (Get-Content -LiteralPath $marker -Raw).Trim()
    } else { '' }
    if ($ForceNpmInstall -or -not (Test-Path -LiteralPath $viteShim) -or $installedHash -ne $lockHash) {
        Write-Host "Installing locked npm dependencies for $client (npm ci) ..."
        & npm.cmd ci --prefix $dir
        if ($LASTEXITCODE -ne 0) {
            Stop-Startup "npm ci failed for $client." "فشل تثبيت حزم npm لواجهة $client."
        }
        [System.IO.File]::WriteAllText($marker, $lockHash)
    } else {
        Write-Host "[OK] $client npm dependencies are current."
    }
}

$scheme = if ($WebHttps) { 'https' } else { 'http' }
Write-Host ''
Write-Host 'GhaylStack local URLs / روابط غَيْل المحلية:'
Write-Host '  Aspire   https://localhost:15888  (may request dashboard token)'
Write-Host "  Admin    $($scheme)://localhost:5173"
Write-Host "  Dashboard $($scheme)://localhost:5174"
Write-Host '  API      Open the HTTPS endpoint shown inside Aspire (usually https://localhost:7030)'
Write-Host '  Ctrl+C   Stop the local AppHost and its managed services'
Write-Host ''
if ($WebHttps) {
    Write-Warning 'Local RustFS presigned HTTP URLs may be blocked as mixed content in HTTPS Vite pages. Use production Caddy for full HTTPS file uploads.'
}
& dotnet run --project $appHostPath --launch-profile https
exit $LASTEXITCODE
