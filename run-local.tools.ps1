# Windows PowerShell 5.1-compatible helpers for run-local.ps1.
function Get-LocalToolPath {
    # Preserve the resolved binaries, including tools with spaces in their paths.
    # Do not write user or machine environment settings.
    $tools = 'dotnet.exe','node.exe','npm.cmd','docker.exe','git.exe','powershell.exe','pwsh.exe','aspire.exe','wsl.exe'
    $dirs = foreach ($name in $tools) {
        $tool = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($tool) { Split-Path -Parent $tool.Source }
    }
    $dirs = @($dirs) + @($env:SystemRoot, "$env:SystemRoot\System32", "$env:SystemRoot\System32\Wbem")
    return ($dirs | Select-Object -Unique) -join ';'
}

function Get-LocalDockerOS([string]$DockerPath, [int]$TimeoutMs) {
    # A half-started Desktop engine can leave the CLI waiting for several minutes.
    # Only the probe we created may be stopped. Never stop the daemon or containers.
    $probe = New-Object System.Diagnostics.Process
    try {
        $probe.StartInfo.FileName = $DockerPath
        $probe.StartInfo.Arguments = 'version --format "{{.Server.Os}}"'
        $probe.StartInfo.UseShellExecute = $false
        $probe.StartInfo.CreateNoWindow = $true
        $probe.StartInfo.RedirectStandardOutput = $true
        $probe.StartInfo.RedirectStandardError = $true
        [void]$probe.Start()
        $output = $probe.StandardOutput.ReadToEndAsync()
        $null = $probe.StandardError.ReadToEndAsync()
        if (-not $probe.WaitForExit($TimeoutMs)) {
            try { $probe.Kill() } catch [System.InvalidOperationException] { }
            return ''
        }
        if ($probe.ExitCode -eq 0 -and $output.Wait(500)) {
            return $output.Result.Trim()
        }
    } catch [System.ComponentModel.Win32Exception] {
        throw "Docker CLI could not start / تعذّر تشغيل أداة Docker. $($_.Exception.Message)"
    } finally {
        $probe.Dispose()
    }
    return ''
}

function Wait-LocalDockerEngine([string]$DockerPath, [switch]$Recover) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $budget = if ($Recover) { 120000 } else { 15000 }
    $nextMessage = 0
    do {
        $remaining = [int]($budget - $clock.ElapsedMilliseconds)
        if ($remaining -le 0) { break }
        $os = Get-LocalDockerOS $DockerPath ([Math]::Min(15000, $remaining))
        if ($os -or -not $Recover) { return $os }
        if ($clock.ElapsedMilliseconds -ge $nextMessage) {
            $seconds = [Math]::Ceiling(($budget - $clock.ElapsedMilliseconds) / 1000)
            if ($seconds -gt 0) {
                Write-Host "Waiting for Docker Linux engine ($seconds s) / بانتظار محرك Docker. شغّله الآن إذا كان متوقفًا."
            }
            $nextMessage = $clock.ElapsedMilliseconds + 15000
        }
        $pause = [Math]::Min(2000, [int]($budget - $clock.ElapsedMilliseconds))
        if ($pause -gt 0) { Start-Sleep -Milliseconds $pause }
    } while ($clock.ElapsedMilliseconds -lt $budget)
    return ''
}

function Test-LocalClientInstall([string]$Directory) {
    $required = @(
        'node_modules\.bin\vite.cmd',
        'node_modules\vite\bin\vite.js',
        'node_modules\.bin\tsc.cmd',
        'node_modules\typescript\bin\tsc'
    )
    foreach ($relative in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $Directory $relative) -PathType Leaf)) { return $false }
    }
    return $true
}
