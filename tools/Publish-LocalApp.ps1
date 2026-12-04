<#
.SYNOPSIS
    Publishes Task Organizer to %LOCALAPPDATA%\TaskOrganizer\app and runs it in the background,
    starting at every logon with no window. Run it again whenever new code should go live.

.DESCRIPTION
    1. Stops the background copy if it is running (only the copy in the app folder).
    2. Publishes a Release build of the repository into the app folder.
    3. Registers (or updates) the Windows scheduled task "TaskOrganizer app" to start it at logon.
    4. Starts it and waits until it answers on http://localhost:5142.

    The data stays in %LOCALAPPDATA%\TaskOrganizer (database, backups, tokens); this script never
    touches it. The app backs the database up itself before applying a schema change.
#>
[CmdletBinding()]
param(
    [string]$Repository,
    [int]$Port = 5142
)

$ErrorActionPreference = 'Stop'
if (-not $Repository) {
    # Windows PowerShell 5.1 only knows the script's own folder once the script body runs.
    $Repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
}
$taskName = 'TaskOrganizer app'
$dataFolder = Join-Path $env:LOCALAPPDATA 'TaskOrganizer'
$appFolder = Join-Path $dataFolder 'app'
$exe = Join-Path $appFolder 'TaskOrganizer.Web.exe'
$address = "http://localhost:$Port"

function Test-AppAnswers {
    try {
        (Invoke-WebRequest -Uri $address -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200
    } catch {
        $false
    }
}

# 1. Stop the background copy, and only that copy.
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $taskName
}
Get-CimInstance Win32_Process -Filter "Name = 'TaskOrganizer.Web.exe'" |
    Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($appFolder, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force; Write-Host "Stopped the running copy (process $($_.ProcessId))." }
Start-Sleep -Seconds 2

if (Test-AppAnswers) {
    throw "Something else is already answering on $address, probably 'dotnet run' from the repository. Stop it first, then run this again."
}

# 2. Publish.
Write-Host "Publishing $Repository to $appFolder ..."
dotnet publish (Join-Path $Repository 'src\TaskOrganizer.Web') -c Release -o $appFolder --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE). The previous copy was not restarted." }

# 3. Register the logon task. conhost --headless keeps the console window from appearing.
$workbook = Join-Path $Repository 'refs\Time_Log.xlsx'
$arguments = "--headless `"$exe`" --urls=$address --Import:WorkbookPath=`"$workbook`""
$action = New-ScheduledTaskAction -Execute 'conhost.exe' -Argument $arguments -WorkingDirectory $appFolder
$trigger = New-ScheduledTaskTrigger -AtLogOn -User ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name)
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
    -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$principal = New-ScheduledTaskPrincipal -UserId ([System.Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $taskName -Description "Runs Task Organizer in the background at $address. Published by tools\Publish-LocalApp.ps1." `
    -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null

# 4. Start it and wait for it to answer.
Start-ScheduledTask -TaskName $taskName
for ($i = 0; $i -lt 30 -and -not (Test-AppAnswers); $i++) { Start-Sleep -Seconds 1 }
if (Test-AppAnswers) {
    Write-Host "Task Organizer is running at $address and will start at every logon."
} else {
    throw "The app did not answer at $address within 30 seconds. Check the task 'TaskOrganizer app' in Task Scheduler."
}
