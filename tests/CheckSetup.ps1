# This test requires a clean, disposable GitHub-hosted Windows VM.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Run only on a hosted GitHub Actions VM.'
}
$root = Join-Path $env:ProgramFiles 'LeiRoute'
$agent = Join-Path $root 'LeiRoute.Agent.exe'
$exe = (Resolve-Path "$PSScriptRoot\..\build\LeiRoute.exe").Path
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$legacy = 'LeiRoute - VALORANT'
if ((Test-Path -LiteralPath $root) -or (Get-ScheduledTask -TaskName 'LeiRoute*' -ErrorAction SilentlyContinue)) {
    throw 'Refusing to touch an existing installation.'
}

function Invoke-LeiRouteSetup([string]$operation, [string]$data = '') {
    $arguments = "--$operation $sid"
    if ($data) { $arguments += ' ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($data)) }
    $process = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(30000)) {
        $process.Kill()
        throw "Timed out while running $operation"
    }
    if ($process.ExitCode -ne 0) { throw "$operation failed with code $($process.ExitCode)" }
}

function Assert-LeiRouteState([string]$expected) {
    $status = Join-Path $root 'status.txt'
    for ($try = 0; $try -lt 30; $try++) {
        if ((Test-Path -LiteralPath $status) -and ((Get-Content -LiteralPath $status -TotalCount 1) -eq $expected)) {
            Write-Output "Verified installed monitor state $expected."
            return
        }
        Start-Sleep -Milliseconds 400
    }
    throw "The installed task did not report $expected."
}

# Reproduce the old registration and ownership layout, without downloading or
# launching a previous binary. No game, relay, or active destination is used.
New-Item -ItemType Directory -Path $root | Out-Null
Copy-Item -LiteralPath $exe -Destination $agent
[IO.File]::WriteAllText((Join-Path $root 'owner.txt'), $sid)
$action = New-ScheduledTaskAction -Execute $agent -Argument '--monitor'
$principal = New-ScheduledTaskPrincipal -UserId $sid -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName $legacy -Action $action -Principal $principal | Out-Null

Invoke-LeiRouteSetup 'install' "LeiRoute/1`nAuto`n`n`n`n"
if (Get-ScheduledTask -TaskName $legacy -ErrorAction SilentlyContinue) { throw 'Legacy task still registered' }
$job = Get-ScheduledTask -TaskName 'LeiRoute'
if ($job.Actions.Count -ne 1 -or $job.Actions[0].Execute -ne $agent -or $job.Actions[0].Arguments -ne '--monitor' -or
    $job.Triggers[0].CimClass.CimClassName -ne 'MSFT_TaskLogonTrigger' -or $job.Principal.RunLevel -ne 'Highest') {
    throw 'Unexpected logon task'
}
Write-Output 'Verified migration and logon task.'
Assert-LeiRouteState 'NoTunnel'
Invoke-LeiRouteSetup 'install' "LeiRoute/1`nLeiGod`n`n`n`n"
Assert-LeiRouteState 'Idle'
Invoke-LeiRouteSetup 'install' "LeiRoute/1`nProcess`nSample-TUN`n`n`nC:\Test\NoRunningBooster.exe"
if (!(Test-Path -LiteralPath (Join-Path $root 'profile.txt'))) { throw 'Missing saved profile' }
Write-Output 'Verified profile update.'
Assert-LeiRouteState 'NoProcess'
Invoke-LeiRouteSetup 'uninstall'
if ((Test-Path -LiteralPath $root) -or (Get-ScheduledTask -TaskName 'LeiRoute' -ErrorAction SilentlyContinue)) {
    throw 'Incomplete uninstall'
}
Write-Output 'Verified uninstall.'
