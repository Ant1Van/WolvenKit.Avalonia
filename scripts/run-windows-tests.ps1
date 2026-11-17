#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$ResultsDirectory
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$localBase = [Environment]::GetFolderPath('LocalApplicationData')
if ([string]::IsNullOrEmpty($localBase)) {
    $localBase = [IO.Path]::GetTempPath()
}
$localRoot = Join-Path $localBase 'WolvenKit-Phase2.5-Validation'
$started = [DateTimeOffset]::UtcNow
$runId = 'run-{0}-{1}' -f $started.ToString('yyyyMMddTHHmmssfffZ'), [Guid]::NewGuid().ToString('N')
$runDirectory = Join-Path $localRoot $runId
[void][IO.Directory]::CreateDirectory($runDirectory)

$harness = Join-Path $PSScriptRoot 'WolvenKit.WindowsSandboxHarness.exe'

function Invoke-HarnessMode {
    param([string]$Mode)

    $process = New-Object System.Diagnostics.Process
    $stdout = ''
    $stderr = ''
    $exitCode = $null
    $processError = $null
    try {
        $process.StartInfo.FileName = $harness
        $process.StartInfo.Arguments = $Mode
        $process.StartInfo.WorkingDirectory = $PSScriptRoot
        $process.StartInfo.UseShellExecute = $false
        $process.StartInfo.CreateNoWindow = $true
        $process.StartInfo.RedirectStandardOutput = $true
        $process.StartInfo.RedirectStandardError = $true
        $process.StartInfo.StandardOutputEncoding = $utf8
        $process.StartInfo.StandardErrorEncoding = $utf8
        if (-not $process.Start()) {
            throw 'The harness process did not start.'
        }
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $exitCode = $process.ExitCode
        $stdout = $outputTask.GetAwaiter().GetResult()
        $stderr = $errorTask.GetAwaiter().GetResult()
    }
    catch {
        $processError = $_.Exception.Message
    }
    finally {
        $process.Dispose()
    }

    $stdoutFile = "$Mode.stdout.txt"
    $stderrFile = "$Mode.stderr.txt"
    $exitCodeFile = "$Mode.exit-code.txt"
    [IO.File]::WriteAllText((Join-Path $runDirectory $stdoutFile), $stdout, $utf8)
    [IO.File]::WriteAllText((Join-Path $runDirectory $stderrFile), $stderr, $utf8)
    $exitText = if ($null -eq $exitCode) { 'UNAVAILABLE' } else { [string]$exitCode }
    [IO.File]::WriteAllText((Join-Path $runDirectory $exitCodeFile), $exitText + [Environment]::NewLine, $utf8)
    if ($processError) {
        [IO.File]::WriteAllText((Join-Path $runDirectory "$Mode.runner-error.txt"), $processError, $utf8)
    }

    [pscustomobject]@{
        Output = $stdout
        Result = [ordered]@{
            mode = $Mode
            status = 'FAIL'
            exitCode = $exitCode
            stdout = $stdoutFile
            stderr = $stderrFile
            exitCodeFile = $exitCodeFile
            runnerError = [bool]$processError
        }
    }
}

function Read-DiagnosticValue {
    param([string]$Output, [string]$Label)

    $match = [regex]::Match($Output, '(?m)^' + [regex]::Escape($Label) + ': ([^\r\n]+)')
    if ($match.Success) {
        $match.Groups[1].Value.Trim()
    }
}

$diagnose = Invoke-HarnessMode 'diagnose'
$os = Read-DiagnosticValue $diagnose.Output 'OS'
$architecture = Read-DiagnosticValue $diagnose.Output 'Process architecture'
$dotnet = Read-DiagnosticValue $diagnose.Output 'Runtime'
if ($diagnose.Result.exitCode -eq 0 -and -not $diagnose.Result.runnerError -and
    $os -match '\bWindows\b' -and $architecture -eq 'X64' -and $dotnet -match '^\.NET \d') {
    $diagnose.Result.status = 'PASS'
}

$failClosed = Invoke-HarnessMode 'assert-fail-closed'
if ($failClosed.Result.exitCode -eq 0 -and -not $failClosed.Result.runnerError -and
    $failClosed.Output.Contains('PASS: Windows selected the fail-closed launcher and returned UnsupportedPlatform.')) {
    $failClosed.Result.status = 'PASS'
}

$full = Invoke-HarnessMode 'full'
if ($full.Result.exitCode -eq 2 -and -not $full.Result.runnerError -and
    $full.Output.Contains('BLOCKED: full Windows sandbox probes require a verified backend.')) {
    $full.Result.status = 'BLOCKED'
}

$tests = @($diagnose.Result, $failClosed.Result, $full.Result)
$overallStatus = if ($tests.status -contains 'FAIL') { 'FAIL' } else { 'PASS' }
$summary = [ordered]@{
    schemaVersion = 1
    runId = $runId
    startedUtc = $started.ToString('o')
    finishedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    overallStatus = $overallStatus
    windowsVersion = $os
    processArchitecture = $architecture
    dotnetVersion = $dotnet
    tests = $tests
}
$summaryJson = $summary | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $runDirectory 'summary.json'), $summaryJson + [Environment]::NewLine, $utf8)

foreach ($test in $tests) {
    Write-Host ('{0} {1} (exit {2})' -f $test.mode, $test.status, $test.exitCode)
}
Write-Host "Local results: $runDirectory"

if ($PSBoundParameters.ContainsKey('ResultsDirectory')) {
    try {
        $export = Get-Item -LiteralPath $ResultsDirectory
        if (-not $export.PSIsContainer -or $export.PSProvider.Name -ne 'FileSystem') {
            throw 'The export path must be an existing filesystem directory.'
        }
        $published = Join-Path $export.FullName $runId
        if ([IO.Directory]::Exists($published)) {
            throw 'A run with this name already exists in the export directory.'
        }
        $partial = Join-Path $export.FullName "$runId.partial"
        Copy-Item -LiteralPath $runDirectory -Destination $partial -Recurse
        Rename-Item -LiteralPath $partial -NewName $runId
        Write-Host "Exported results: $published"
    }
    catch {
        Write-Warning 'Export did not complete. The original results are in the local directory shown above.'
    }
}

if ($overallStatus -eq 'FAIL') {
    exit 1
}
exit 0
