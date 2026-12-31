<#
.SYNOPSIS
Starts the built NexGrades.App against a throwaway database and fails unless it starts cleanly.

.DESCRIPTION
The automated form of the smoke start (.claude/skills/smoke-start/SKILL.md). It only shows that the app starts; it is
no UI test. The database and the settings file are in a new temp folder. The log folder cannot be moved, so the script
reads the app's usual one and keeps only the lines written since this start. The app is stopped by its own process id,
and the temp folder is removed, however the run ends.

It passes only when the process is still running after the wait, has a visible window of its own that is not a message
box, shows no message box, and the log has at least one "starting on" line and no ERR or FTL line.

.PARAMETER OutputDirectory
Receives smoke-start.log: the result and the log lines of this run. It is created when missing.

.PARAMETER AppPath
The executable to start. Default: the Debug build of the App in this repository.

.PARAMETER WaitSeconds
How long the app must keep running.

.PARAMETER WindowTimeoutSeconds
How much longer a slow machine may take after that until the app's window is visible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory,

    [string] $AppPath,

    [ValidateRange(5, 600)]
    [int] $WaitSeconds = 30,

    [ValidateRange(0, 600)]
    [int] $WindowTimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'

if (-not $AppPath)
{
    $AppPath = Join-Path $PSScriptRoot '..\..\src\NexGrades\NexGrades.App\bin\Debug\net11.0-windows\NexGrades.App.exe'
}
$AppPath = (Resolve-Path -LiteralPath $AppPath).Path

# A failed start shows a modal message box and the process stays alive behind it, so look for the box itself. Both
# the app's own box and the one of the .NET host use the standard dialog window class, #32770.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SmokeStartWindows
{
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    public static string[] VisibleClassNames(int processId)
    {
        var names = new List<string>();
        EnumWindows((window, parameter) =>
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner == processId && IsWindowVisible(window))
            {
                var name = new StringBuilder(256);
                GetClassName(window, name, name.Capacity);
                names.Add(name.ToString());
            }

            return true;
        }, IntPtr.Zero);
        return names.ToArray();
    }
}
'@

$temp = Join-Path ([IO.Path]::GetTempPath()) "nexgrades-smoke-$([guid]::NewGuid())"
New-Item -ItemType Directory -Path $temp | Out-Null
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null

$variables = @{
    DOTNET_ENVIRONMENT          = 'Development'
    ConnectionStrings__sqlite   = "Data Source=$(Join-Path $temp 'smoke.db')"
    Settings__FilePath          = Join-Path $temp 'settings.json'
}
$previous = @{}
$process = $null
$exited = $false
$exitCode = $null
$windows = @()
try
{
    foreach ($name in $variables.Keys)
    {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $variables[$name])
    }

    $start = [DateTimeOffset]::Now
    $process = Start-Process -FilePath $AppPath -WorkingDirectory $temp -WindowStyle Minimized -PassThru
    # Without a handle taken while the process lives, ExitCode stays empty.
    $null = $process.Handle

    if (-not $process.WaitForExit($WaitSeconds * 1000))
    {
        # A running process is not enough: a start that hangs, for example in a migration, never shows its window.
        $deadline = [DateTime]::UtcNow.AddSeconds($WindowTimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline -and
            @([SmokeStartWindows]::VisibleClassNames($process.Id) | Where-Object { $_ -ne '#32770' }).Count -eq 0)
        {
            if ($process.WaitForExit(1000)) { break }
        }
    }

    $exited = $process.HasExited
    if ($exited)
    {
        $exitCode = $process.ExitCode
    }
    else
    {
        $windows = @([SmokeStartWindows]::VisibleClassNames($process.Id))
    }
}
finally
{
    # Only the process started here is stopped: never by name, because the app may be open on this machine.
    if ($process -and -not $process.HasExited)
    {
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit(5000) | Out-Null
    }
    foreach ($name in $previous.Keys)
    {
        [Environment]::SetEnvironmentVariable($name, $previous[$name])
    }
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

# Every line starts with a 30-character timestamp; lines without one (stack traces) belong to the line before them.
$logDirectory = Join-Path $env:LOCALAPPDATA 'NexGrades\logs'
$lines = New-Object System.Collections.Generic.List[string]
if (Test-Path -LiteralPath $logDirectory)
{
    foreach ($file in Get-ChildItem -LiteralPath $logDirectory -Filter 'nexgrades-*.log' | Sort-Object LastWriteTime)
    {
        $inRun = $false
        foreach ($line in Get-Content -LiteralPath $file.FullName -Encoding UTF8)
        {
            $timestamp = [DateTimeOffset]::MinValue
            if ($line.Length -ge 30 -and [DateTimeOffset]::TryParseExact($line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz',
                    [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref] $timestamp))
            {
                $inRun = $timestamp -ge $start
            }
            if ($inRun) { $lines.Add($line) }
        }
    }
}

$starting = @($lines | Where-Object { $_ -match 'starting on' })
$errors = @($lines | Where-Object { $_ -match '^.{30} \[(ERR|FTL)\]' })
$warnings = @($lines | Where-Object { $_ -match '^.{30} \[WRN\]' })
$dialogs = @($windows | Where-Object { $_ -eq '#32770' })
$appWindows = @($windows | Where-Object { $_ -ne '#32770' })

$failures = @()
if ($starting.Count -eq 0) { $failures += 'the log has no "starting on" line' }
if ($errors.Count -gt 0) { $failures += "the log has $($errors.Count) ERR/FTL line(s)" }
if ($exited) { $failures += "the app exited during the wait with exit code $exitCode" }
if ($dialogs.Count -gt 0) { $failures += 'the app shows a message box' }
if ($appWindows.Count -eq 0) { $failures += 'the app shows no window of its own' }
$classNames = if ($windows.Count -eq 0) { 'none' } else { $windows -join ', ' }

$summary = "starting-on lines: $($starting.Count); ERR/FTL lines: $($errors.Count); WRN lines: $($warnings.Count); " +
    "exited early: $exited; message boxes: $($dialogs.Count); visible windows: $($windows.Count); window classes: $classNames"
$result = if ($failures.Count -eq 0) { "Smoke start passed. $summary" } else { "Smoke start failed: $($failures -join '; '). $summary" }

Set-Content -LiteralPath (Join-Path $OutputDirectory 'smoke-start.log') -Value (@($result) + $lines) -Encoding UTF8

# The database is new and empty, so these lines hold no pupil data.
$errors
$warnings

# On GitHub Actions the result is also an annotation, so it can be read without opening the job log.
$prefix = ''
if ($env:GITHUB_ACTIONS -eq 'true')
{
    $prefix = if ($failures.Count -eq 0) { '::notice title=Smoke start::' } else { '::error title=Smoke start::' }
}
Write-Host "$prefix$result"

if ($failures.Count -gt 0) { exit 1 }
