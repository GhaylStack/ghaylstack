# Windows PowerShell 5.1 regression tests without a Docker daemon.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $root 'run-local.tools.ps1')

$initialPath = $env:PATH
$originalMode = $env:GHAYL_TEST_ENGINE
$fixture = Join-Path $root ('artifacts\launcher test ' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixture | Out-Null
try {
    # Test executable only implements the version probe, never a container runtime.
    $probe = Join-Path $fixture 'engine-probe.exe'
    Add-Type -OutputAssembly $probe -OutputType ConsoleApplication -TypeDefinition @"
using System;
public static class EngineProbe {
    public static int Main(string[] args) {
        if (args.Length != 3 || args[0] != "version" || args[1] != "--format" || args[2] != "{{.Server.Os}}") return 2;
        var mode = Environment.GetEnvironmentVariable("GHAYL_TEST_ENGINE");
        if (mode == "slow") System.Threading.Thread.Sleep(10000);
        if (mode == "offline") return 1;
        Console.WriteLine(mode);
        return 0;
    }
}
"@
    foreach ($mode in 'linux', 'windows', 'offline') {
        $env:GHAYL_TEST_ENGINE = $mode
        $expected = if ($mode -eq 'offline') { '' } else { $mode }
        if ((Wait-LocalDockerEngine $probe) -ne $expected) { throw "Unexpected result for $mode" }
    }
    $env:GHAYL_TEST_ENGINE = 'slow'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    if ((Get-LocalDockerOS $probe 300) -or $timer.Elapsed.TotalSeconds -gt 5) { throw 'Probe deadline failed' }

    & {
        $script:attempts = 0
        function Get-LocalDockerOS {
            $script:attempts++
            if ($script:attempts -eq 1) { return '' }
            return 'linux'
        }
        if ((Wait-LocalDockerEngine $probe -Recover) -ne 'linux' -or $script:attempts -ne 2) {
            throw 'Recovery did not retry exactly once.'
        }
    }

    $env:PATH = $initialPath + (';C:\irrelevant-tool-directory' * 310)
    $short = Get-LocalToolPath
    if ($short.Length -ge 7500 -or $short.Contains('irrelevant-tool-directory')) { throw 'PATH recovery failed' }
    $env:PATH = $short
    foreach ($exe in 'dotnet.exe', 'node.exe', 'npm.cmd', 'powershell.exe') {
        if (-not (Get-Command $exe -CommandType Application)) { throw "Lost $exe" }
    }

    foreach ($relative in 'node_modules\.bin\vite.cmd', 'node_modules\vite\bin\vite.js', 'node_modules\.bin\tsc.cmd') {
        New-Item -ItemType File -Path (Join-Path $fixture $relative) -Force | Out-Null
    }
    if (Test-LocalClientInstall $fixture) { throw 'Incomplete install passed.' }
    New-Item -ItemType File -Path (Join-Path $fixture 'node_modules\typescript\bin\tsc') -Force | Out-Null
    if (-not (Test-LocalClientInstall $fixture)) { throw 'Complete install failed.' }
    Write-Host 'Launcher checks passed: tool discovery, Docker states, timeout, retry and partial installs.'
} finally {
    $env:PATH = $initialPath
    $env:GHAYL_TEST_ENGINE = $originalMode
    $resolved = (Resolve-Path -LiteralPath $fixture).Path
    if ($resolved -eq $fixture -and (Split-Path $resolved -Parent) -eq (Join-Path $root 'artifacts')) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
