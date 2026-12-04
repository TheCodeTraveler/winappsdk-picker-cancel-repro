#!/usr/bin/env pwsh
# Judges one leg from results/<leg>/results.json and the app log, writes the job summary, exits 1 on any mismatch.
param(
    [Parameter(Mandatory)][ValidateSet('bug', 'control', 'fix')][string]$Leg,
    [string]$ResultsRoot = (Join-Path $PSScriptRoot '../results')
)

$ErrorActionPreference = 'Stop'
$legDirectory = Join-Path $ResultsRoot $Leg
$resultsPath = Join-Path $legDirectory 'results.json'
$logPath = Join-Path $legDirectory 'app.log'
$expectedPickers = @('FileSavePicker', 'FolderPicker', 'FileOpenPicker')

$expected = switch ($Leg) {
    'bug' {
        [ordered]@{
            completedWithinTimeout    = $false
            dialogVisibleAfterTrigger = $true
            ownerEnabledAfterTrigger  = $false
            cleanupNeeded             = $true
            completedAfterCleanup     = $true
            finalStatus               = 'Canceled'
        }
    }
    'control' {
        [ordered]@{
            completedWithinTimeout    = $true
            dialogVisibleAfterTrigger = $false
            ownerEnabledAfterTrigger  = $true
            cleanupNeeded             = $false
            finalStatus               = 'Completed'
            resultState               = 'null'
        }
    }
    'fix' {
        [ordered]@{
            completedWithinTimeout    = $true
            dialogVisibleAfterTrigger = $false
            ownerEnabledAfterTrigger  = $true
            cleanupNeeded             = $false
            finalStatus               = 'Canceled'
        }
    }
}

$failures = [System.Collections.Generic.List[string]]::new()
$rows = [System.Collections.Generic.List[string]]::new()

if (-not (Test-Path $resultsPath)) { $failures.Add("results.json is missing: the app did not finish.") }
if (-not (Test-Path $logPath)) { $failures.Add("app.log is missing.") }
elseif (-not (Select-String -Path $logPath -Pattern "^D13-REPRO-DONE leg=$Leg pickers=3$" -Quiet)) {
    $failures.Add("Marker line 'D13-REPRO-DONE leg=$Leg pickers=3' is missing from app.log.")
}

if (Test-Path $resultsPath) {
    $summary = Get-Content $resultsPath -Raw | ConvertFrom-Json
    if ($summary.leg -ne $Leg) { $failures.Add("results.json is for leg '$($summary.leg)', not '$Leg'.") }
    if ($summary.fatalError) { $failures.Add("The app reported an error: $($summary.fatalError)") }

    foreach ($pickerName in $expectedPickers) {
        $picker = @($summary.results) | Where-Object { $_.picker -eq $pickerName }
        if (-not $picker) {
            $failures.Add("${pickerName}: no result recorded.")
            $rows.Add("| $pickerName | all | present | missing | FAIL |")
            continue
        }
        if (-not $picker.dialogAppeared) {
            $failures.Add("${pickerName}: no dialog appeared (infrastructure problem, not a pass).")
            $rows.Add("| $pickerName | dialogAppeared | True | False | FAIL |")
            continue
        }
        foreach ($field in $expected.Keys) {
            $observed = $picker.$field
            $wanted = $expected[$field]
            $ok = "$observed" -eq "$wanted"
            if (-not $ok) { $failures.Add("${pickerName}: $field expected '$wanted', observed '$observed'.") }
            $rows.Add("| $pickerName | $field | $wanted | $observed | $(if ($ok) { 'ok' } else { 'FAIL' }) |")
        }
    }
}

$verdict = if ($failures.Count -eq 0) { 'PASS' } else { 'FAIL' }
$meaning = switch ($Leg) {
    'bug' { 'Pass means the bug is shown: Cancel() left the dialog open and the owner disabled.' }
    'control' { 'Pass means closing the dialog the normal way completes the operation and re-enables the owner.' }
    'fix' { 'Pass means Cancel() plus closing the dialog from user code completes the operation as Canceled.' }
}

$lines = @("### $Leg leg: $verdict", '', $meaning, '', '| Picker | Field | Expected | Observed | Result |', '| --- | --- | --- | --- | --- |') + $rows
if ($failures.Count -gt 0) { $lines += @('', 'Failures:') + ($failures | ForEach-Object { "- $_" }) }
$lines | Out-Host
if ($env:GITHUB_STEP_SUMMARY) { $lines | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8 }

if ($failures.Count -gt 0) { exit 1 }
