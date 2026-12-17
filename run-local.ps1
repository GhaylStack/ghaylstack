# GhaylStack — one-command local Windows startup.
# PowerShell 5.1+; all environment and PATH changes stay in this process and its children.
[CmdletBinding()]
param(
    [switch]$TrustDevCertificate,
    [switch]$WebHttps,
    [switch]$ForceNpmInstall,
    [switch]$Recover,
    [switch]$CheckOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# When a native tool starts Windows PowerShell from pwsh, the inherited module
# path can point at incompatible Core modules. Prefer this host's built-ins.
$env:PSModulePath = (Join-Path $PSHOME 'Modules') + ';' + $env:PSModulePath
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
. (Join-Path $root 'run-local.tools.ps1')
$hostParent = Join-Path $root 'src\Host'
if (-not (Test-Path -LiteralPath $hostParent -PathType Container)) {
    Stop-Startup 'No src/Host folder. Run from the GhaylStack source or a generated Aspire project.' 'لم يُعثر على src/Host؛ شغّل السكربت من المشروع الصحيح.'
}
$hosts = @(Get-ChildItem -LiteralPath $hostParent -Filter '*.AppHost' -Directory)
if ($hosts.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $hosts[0].FullName ($hosts[0].Name + '.csproj')) -PathType Leaf)) {
    Stop-Startup 'Expected one AppHost project in src/Host. For a project without Aspire, start the API separately.' 'يلزم مشروع Aspire واحد. شغّل API مباشرة إذا استبعدت Aspire.'
}
$appHostPath = $hosts[0].FullName
$clients = @('admin', 'dashboard' | Where-Object {
    Test-Path -LiteralPath (Join-Path $root "clients\$_") -PathType Container
})
Require-Executable 'dotnet.exe' 'Install the .NET 11 SDK.'
$sdkList = @(& dotnet.exe --version)
if ($LASTEXITCODE -ne 0 -or -not ($sdkList | Where-Object { $_ -match '^11\.' })) {
    Stop-Startup '.NET 11 SDK matching global.json is required (run dotnet --version).' 'يلزم تثبيت .NET 11 SDK؛ افحص dotnet --list-sdks.'
}

Write-Host '[OK] .NET 11 SDK'
if ($clients.Count -gt 0) {
    Require-Executable 'node.exe' 'Install Node.js 22.13+ or 20.19+.'
    Require-Executable 'npm.cmd' 'Install npm with Node.js.'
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
    Write-Host "[OK] Node.js $nodeVersion / npm"
}

# Restore this shell's PATH even when a check fails or the launcher exits early.
$originalPath = $env:PATH
try {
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
    Stop-Startup 'Docker CLI not found. Configure a Linux container engine. See docs/WINDOWS-LOCAL.md.' 'لم يُعثر على Docker؛ راجع دليل التشغيل المحلي.'
}

# npm adds several project-specific .bin directories before invoking cmd.exe.
if ($clients.Count -gt 0 -and $env:PATH.Length -ge 7500) {
    if ($Recover) {
        $env:PATH = Get-LocalToolPath
        Write-Host "[OK] Short PATH for this launch only / اختُصر مسار الأدوات لهذا التشغيل فقط."
    } else {
        Write-Warning 'Long PATH may hide Vite or tsc from npm. Try .\run-local.cmd -Recover / مسار الأدوات طويل. جرّب أمر الاستعادة.'
    }
}
$dockerPath = (Get-Command docker.exe -CommandType Application | Select-Object -First 1).Source
$dockerOs = Wait-LocalDockerEngine -DockerPath $dockerPath -Recover:$Recover
if (-not $dockerOs) {
    Stop-Startup 'Cannot reach Docker Engine. Start the Linux engine, then try .\run-local.cmd -Recover. Check docker version and docker context show.' 'تعذّر الاتصال بمحرك Docker. شغّل حاويات Linux ثم نفّذ أمر الاستعادة من مجلد المشروع.'
}
if ($dockerOs -ne 'linux') {
    Stop-Startup 'Switch Docker Desktop to Linux containers (not Windows containers).' 'غيّر Docker Desktop إلى وضع حاويات Linux بدل Windows.'
}

Write-Host "[OK] Docker Linux engine"

# Detect occupied Aspire dashboard and frontend ports before any installs or startup.
$requiredPorts = New-Object 'System.Collections.Generic.HashSet[int]'
if ($clients -contains 'admin') { [void]$requiredPorts.Add(5173) }
if ($clients -contains 'dashboard') { [void]$requiredPorts.Add(5174) }
$apiName = $hosts[0].Name -replace '\.AppHost$', '.Api'
foreach ($project in @($appHostPath, (Join-Path $hostParent $apiName))) {
    $launchSettingsPath = Join-Path $project 'Properties\launchSettings.json'
    try {
        $profile = (Get-Content -LiteralPath $launchSettingsPath -Raw | ConvertFrom-Json).profiles.https
        $endpointUrls = @($profile.applicationUrl -split ';')
        if ($project -eq $appHostPath) {
            $dashboardUrl = $endpointUrls[0]
            foreach ($item in $profile.environmentVariables.PSObject.Properties) {
                if ($item.Name -like 'ASPIRE_*_ENDPOINT_URL') { $endpointUrls += $item.Value -split ';' }
            }
        }
        foreach ($address in $endpointUrls) {
            if ([string]::IsNullOrWhiteSpace($address)) { continue }
            $uri = [Uri]$address
            if (-not $uri.IsAbsoluteUri) { throw 'Invalid endpoint' }
            if ($uri.Port -gt 0) { [void]$requiredPorts.Add($uri.Port) }
        }
    } catch {
        Stop-Startup "Cannot read HTTPS endpoints in $launchSettingsPath." 'تعذّر قراءة منافذ التشغيل.'
    }
}

$busyPorts = @()
$listeners = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
foreach ($port in ($listeners | Select-Object -ExpandProperty Port -Unique)) {
    if (-not $requiredPorts.Contains($port)) { continue }
    $busyPorts += $port
    $owners = @()
    if (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue) {
        $owners = @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty OwningProcess -Unique)
    }
    if ($owners.Count -eq 0) { Write-Warning "Port $port is occupied. Inspect netstat -ano / المنفذ مستخدم" }
    foreach ($ownerPid in $owners) {
        $ownerProcess = Get-Process -Id $ownerPid -ErrorAction SilentlyContinue
        $ownerName = if ($null -ne $ownerProcess) { $ownerProcess.ProcessName } else { 'unknown' }
        Write-Warning "Port $port is used by $ownerName (PID $ownerPid) / المنفذ مستخدم"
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

foreach ($client in $clients) {
    $dir = Join-Path $root "clients\\$client"
    if (-not (Test-Path -LiteralPath (Join-Path $dir 'package-lock.json'))) {
        Stop-Startup "Missing clients/$client/package-lock.json." "ملف قفل npm مفقود في clients/$client."
    }

    $lock = Join-Path $dir 'package-lock.json'
    $lockHash = (Get-FileHash -LiteralPath $lock -Algorithm SHA256).Hash
    $marker = Join-Path $dir 'node_modules\.ghaylstack-lock-sha256'
    $installedHash = if (Test-Path -LiteralPath $marker -PathType Leaf) {
        ([string](Get-Content -LiteralPath $marker -Raw)).Trim()
    } else { '' }
    if ($ForceNpmInstall -or -not (Test-LocalClientInstall $dir) -or $installedHash -ne $lockHash) {
        Write-Host "Installing locked npm dependencies for $client (npm ci) ..."
        & npm.cmd ci --prefix $dir
        if ($LASTEXITCODE -ne 0) {
            Stop-Startup "npm ci failed for $client." "فشل تثبيت حزم npm لواجهة $client."
        }
        if (-not (Test-LocalClientInstall $dir)) {
            Stop-Startup "Missing Vite or TypeScript in $client. Check npm config get omit and include dev dependencies." "تحقّق من تثبيت تبعيات التطوير في واجهة $client."
        }
        [System.IO.File]::WriteAllText($marker, $lockHash)
    } else {
        Write-Host "[OK] $client npm dependencies are current."
    }
}

$scheme = if ($WebHttps) { 'https' } else { 'http' }
Write-Host ''
Write-Host 'GhaylStack local URLs / روابط غَيْل المحلية:'
Write-Host "  Aspire   $dashboardUrl  (may request dashboard token)"
if ($clients -contains 'admin') { Write-Host "  Admin    $($scheme)://localhost:5173" }
if ($clients -contains 'dashboard') { Write-Host "  Dashboard $($scheme)://localhost:5174" }
Write-Host '  API      Open the HTTPS endpoint shown inside Aspire (usually https://localhost:7030)'
if ($clients.Count -gt 0) {
    Write-Host '  First sign-in: wait for demo seeding, then use the development account picker.'
    Write-Host '  للدخول أول مرة، انتظر اكتمال تهيئة البيانات التجريبية ثم اختر الحساب من شاشة الدخول.'
    if ($clients -contains 'admin') { Write-Host '  Admin: root / إدارة المنصة' }
    if ($clients -contains 'dashboard') { Write-Host '  Dashboard: acme / مساحة المؤسسة التجريبية' }
}
Write-Host '  Ctrl+C   Stop the local AppHost and its managed services'
Write-Host ''
if ($WebHttps) {
    Write-Warning 'Local RustFS presigned HTTP URLs may be blocked as mixed content in HTTPS Vite pages. Use production Caddy for full HTTPS file uploads.'
}
& dotnet run --project $appHostPath --launch-profile https
exit $LASTEXITCODE
} finally {
    $env:PATH = $originalPath
}
