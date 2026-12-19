param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$Arguments,
    [Parameter(Mandatory)][string]$Suite,
    [ValidateRange(1,600)][int]$StageTimeoutSeconds=120
)
$ErrorActionPreference='Stop'
# Keep the deadline outside the UI thread, CLR and thread pool under test.
$runner=[Diagnostics.Process]::new()
$runner.StartInfo.FileName=(Resolve-Path -LiteralPath $Executable).Path
$runner.StartInfo.Arguments=$Arguments
$runner.StartInfo.UseShellExecute=$false
$runner.StartInfo.CreateNoWindow=$true
$runner.StartInfo.RedirectStandardOutput=$true
$runner.StartInfo.RedirectStandardError=$true
$runner.StartInfo.StandardOutputEncoding=[Text.Encoding]::UTF8
$runner.StartInfo.StandardErrorEncoding=[Text.Encoding]::UTF8
$stage="$Suite startup"
$errors=$null
$clock=[Diagnostics.Stopwatch]::StartNew()
$nextReport=15
try {
    if (!$runner.Start()) { throw "Could not start $Suite tests." }
    $errors=$runner.StandardError.ReadToEndAsync()
    $line=$runner.StandardOutput.ReadLineAsync()
    while ($true) {
        $elapsed=[int][Math]::Floor($clock.Elapsed.TotalSeconds)
        if ($elapsed -ge $StageTimeoutSeconds) {
            throw "Test timeout after ${elapsed}s in $stage (suite $Suite, PID $($runner.Id))."
        }
        if ($elapsed -ge $nextReport) {
            Write-Output "[waiting] $stage ${elapsed}s"
            $nextReport+=15
        }
        if (!$line.Wait(500)) {
            # A descendant may still hold the pipe after the runner has exited.
            if ($runner.HasExited -and !$line.Wait(500)) { break }
            continue
        }
        $value=$line.GetAwaiter().GetResult()
        if ($null -eq $value) {
            if ($runner.WaitForExit(500)) { break }
            continue
        }
        if ($value.StartsWith('[test] ') -and $stage -cne $value.Substring(7)) {
            $stage=$value.Substring(7)
            $clock.Restart()
            $nextReport=15
        }
        Write-Output $value
        $line=$runner.StandardOutput.ReadLineAsync()
    }
    if ($runner.ExitCode -ne 0) {
        throw ('Tests failed in {0} (PID {1}, exit 0x{2:X8}).' -f $stage,$runner.Id,$runner.ExitCode)
    }
} finally {
    try {
        if ($null -ne $errors) {
            if (!$runner.HasExited) {
                try {
                    if ($PSVersionTable.PSVersion.Major -ge 7) { $runner.Kill($true) } else { $runner.Kill() }
                } catch { if (!$runner.HasExited) { Write-Warning $_.Exception.Message } }
                if ($runner.WaitForExit(3000)) { Write-Warning "Stopped test PID $($runner.Id) in $stage." }
                else { Write-Warning 'Test runner exit not observed.' }
            }
            if ($errors.Wait(1000) -and $errors.Result) { [Console]::Error.WriteLine($errors.Result.TrimEnd()) }
        }
    } finally { $runner.Dispose() }
}
