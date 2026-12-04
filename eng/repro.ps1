<#
.SYNOPSIS
    One command: builds the app, runs it for a leg and asserts the result.
    Needs Windows x64, PowerShell 7, the .NET SDK from global.json and an interactive desktop (the app shows real file dialogs).
.DESCRIPTION
    -Phase splits the work so CI can report a build failure, a run failure and a mismatch as separate steps.
#>
param(
    [Parameter(Mandatory)][ValidateSet('bug', 'control', 'fix')][string]$Leg,
    [ValidateSet('All', 'Build', 'Run', 'Assert')][string]$Phase = 'All',
    [int]$TimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$appDirectory = Join-Path $root 'artifacts/app'
$resultsDirectory = Join-Path $root "results/$Leg"

if ($Phase -in 'All', 'Build') {
    dotnet build (Join-Path $root 'PickerCancelRepro.csproj') -c Release -o $appDirectory
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
}

if ($Phase -in 'All', 'Run') {
    $exe = Join-Path $appDirectory 'PickerCancelRepro.exe'
    if (-not (Test-Path $exe)) { throw "The app was not built: $exe is missing." }

    # A stale result from an earlier run must never satisfy the assertions.
    if (Test-Path $resultsDirectory) { Remove-Item $resultsDirectory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $resultsDirectory | Out-Null

    $process = Start-Process -FilePath $exe `
        -ArgumentList '--leg', $Leg, '--out', "`"$resultsDirectory`"" `
        -RedirectStandardOutput (Join-Path $resultsDirectory 'app.log') `
        -RedirectStandardError (Join-Path $resultsDirectory 'app.err.log') `
        -NoNewWindow -PassThru
    # Reading Handle keeps the process handle open so ExitCode is still available after the process exits.
    $null = $process.Handle
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        $process.Kill($true)
        throw "The app did not exit within $TimeoutSeconds s."
    }
    Get-Content (Join-Path $resultsDirectory 'app.log')
    Get-Content (Join-Path $resultsDirectory 'app.err.log')
    "app exit code: $($process.ExitCode)" | Tee-Object (Join-Path $resultsDirectory 'exit-code.txt')
    if ($process.ExitCode -ne 0) { throw "The app exited with code $($process.ExitCode) (2 = no dialog appeared, 3 = crash)." }
}

if ($Phase -in 'All', 'Assert') {
    & (Join-Path $PSScriptRoot 'assert-results.ps1') -Leg $Leg
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
