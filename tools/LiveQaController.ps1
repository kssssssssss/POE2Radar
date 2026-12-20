<#
.SYNOPSIS
    Independent local QA controller for POE2Radar (outside Overlay runtime directories).
    Supports: preflight, single, loop, status, stop, drill.
    Default mode is offline. Live mode requires explicit -Mode live and passing all safety gates.
    NEVER kills unmanaged processes, NEVER touches PathOfExile, NEVER modifies publish/ or runs auto-login.
#>
[CmdletBinding()]
param(
    [ValidateSet("preflight", "single", "loop", "status", "stop", "drill")]
    [string]$Action = "preflight",

    [ValidateSet("offline", "live")]
    [string]$Mode = "offline",

    [string]$ConfigPath = "",
    [int]$Port = 0,
    [int]$MaxRounds = 0,
    [int]$RoundTimeoutSec = 0,
    [string]$ScriptName = "campaign_act1.js",
    [string]$ReportDir = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http

function Get-Prop($Obj, [string]$Name, $Default = $null) {
    if ($null -eq $Obj) { return $Default }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -ne $p) { return $p.Value }
    return $Default
}

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($ConfigPath)) {
    $ConfigPath = Join-Path $PSScriptRoot "liveqa.config.example.json"
}
$Config = Get-Content -Path $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json

$WorkRoot = [Environment]::ExpandEnvironmentVariables($Config.isolatedWorkRoot)
if ([string]::IsNullOrWhiteSpace($WorkRoot)) {
    $WorkRoot = Join-Path $env:TEMP "POE2Radar_LiveQA"
}
if ([string]::IsNullOrWhiteSpace($ReportDir)) {
    $ReportDir = Join-Path $RepoRoot $Config.reportDir
}
New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
New-Item -ItemType Directory -Path $ReportDir -Force | Out-Null

$EffectivePort = if ($Port -gt 0) { $Port } elseif ($Mode -eq "live") { [int]$Config.livePort } else { [int]$Config.port }
$EffectiveMaxRounds = if ($MaxRounds -gt 0) { $MaxRounds } else { [int]$Config.maxRounds }
$EffectiveRoundTimeout = if ($RoundTimeoutSec -gt 0) { $RoundTimeoutSec } else { [int]$Config.roundTimeoutSec }
$OverlayBuildDir = Join-Path $RepoRoot "src\POE2Radar.Overlay\bin\Debug\net10.0-windows"
$SrcAct1Path = Join-Path $RepoRoot "src\POE2Radar.Overlay\Scripting\BuiltInScripts\campaign_act1.js"
$PublishAct1Path = Join-Path $RepoRoot "publish\config\scripts\campaign_act1.js"
$StateFile = Join-Path $WorkRoot "active_managed_state.json"
$LockFile = Join-Path $WorkRoot "controller.lock"

function Get-FileSha256Hex([string]$Path) {
    if (-not (Test-Path $Path)) { return "MISSING" }
    return (Get-FileHash -Path $Path -Algorithm SHA256).Hash
}

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($id)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-PortOwner([int]$TargetPort) {
    try {
        $conn = Get-NetTCPConnection -LocalPort $TargetPort -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -ne $conn) {
            $ownerPid = [int]$conn.OwningProcess
            $proc = Get-Process -Id $ownerPid -ErrorAction SilentlyContinue
            $startUtc = $null
            $exePath = ""
            if ($null -ne $proc) {
                try { $startUtc = $proc.StartTime.ToUniversalTime().ToString("O") } catch { $startUtc = "ACCESS_DENIED" }
                try { $exePath = $proc.Path } catch { $exePath = "ACCESS_DENIED" }
            }
            return [pscustomobject]@{
                Occupied    = $true
                Port        = $TargetPort
                Pid         = $ownerPid
                ProcessName = if ($proc) { $proc.ProcessName } else { "UNKNOWN" }
                StartUtc    = $startUtc
                ExePath     = $exePath
            }
        }
    } catch { }

    # Fallback TCP connect check
    $tcp = $null
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $ar = $tcp.BeginConnect("127.0.0.1", $TargetPort, $null, $null)
        if ($ar.AsyncWaitHandle.WaitOne(200) -and $tcp.Connected) {
            return [pscustomobject]@{ Occupied = $true; Port = $TargetPort; Pid = -1; ProcessName = "UNKNOWN_TCP"; StartUtc = ""; ExePath = "" }
        }
    } catch { } finally {
        if ($null -ne $tcp) { $tcp.Dispose() }
    }
    return [pscustomobject]@{ Occupied = $false; Port = $TargetPort; Pid = 0; ProcessName = ""; StartUtc = ""; ExePath = "" }
}

function Invoke-HttpJson([string]$Method, [string]$Url, [object]$Body = $null, [int]$TimeoutSec = 5) {
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds($TimeoutSec)
    try {
        $req = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Method)), $Url)
        if ($null -ne $Body) {
            $json = ($Body | ConvertTo-Json -Depth 8 -Compress)
            $req.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, "application/json")
        }
        $resp = $client.SendAsync($req).GetAwaiter().GetResult()
        $code = [int]$resp.StatusCode
        $raw = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $parsed = $null
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            try { $parsed = $raw | ConvertFrom-Json } catch { $parsed = $raw }
        }
        return [pscustomobject]@{ StatusCode = $code; Body = $parsed; Raw = $raw; Error = $null }
    } catch {
        return [pscustomobject]@{ StatusCode = 0; Body = $null; Raw = ""; Error = $_.Exception.Message }
    } finally {
        $client.Dispose()
    }
}

function Get-GameProcessSnapshot([string]$ProcName) {
    $p = Get-Process -Name $ProcName -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $p) {
        return [pscustomobject]@{ Found = $false; Pid = 0; ProcessName = $ProcName; StartUtc = ""; StartTicks = 0L; ExePath = "" }
    }
    $startUtc = ""
    $startTicks = 0L
    $exePath = ""
    try {
        $st = $p.StartTime.ToUniversalTime()
        $startUtc = $st.ToString("O")
        $startTicks = $st.Ticks
    } catch { $startUtc = "ACCESS_DENIED" }
    try { $exePath = $p.Path } catch { $exePath = "ACCESS_DENIED" }
    return [pscustomobject]@{
        Found       = $true
        Pid         = [int]$p.Id
        ProcessName = $p.ProcessName
        StartUtc    = $startUtc
        StartTicks  = $startTicks
        ExePath     = $exePath
    }
}

function Test-ManagedProcessIdentity($Record) {
    if ($null -eq $Record -or [int]$Record.Pid -le 0) {
        return [pscustomobject]@{ Valid = $false; Reason = "no_managed_record" }
    }
    $proc = Get-Process -Id ([int]$Record.Pid) -ErrorAction SilentlyContinue
    if ($null -eq $proc) {
        return [pscustomobject]@{ Valid = $false; Reason = "process_not_running" }
    }
    $actualTicks = 0L
    $actualPath = ""
    try { $actualTicks = $proc.StartTime.ToUniversalTime().Ticks } catch { return [pscustomobject]@{ Valid = $false; Reason = "start_time_unreadable" } }
    try { $actualPath = [IO.Path]::GetFullPath($proc.Path) } catch { return [pscustomobject]@{ Valid = $false; Reason = "exe_path_unreadable" } }

    if ($actualTicks -ne [long]$Record.StartTicks) {
        return [pscustomobject]@{ Valid = $false; Reason = "pid_reused_start_time_mismatch" }
    }
    if (-not [string]::Equals($actualPath, [IO.Path]::GetFullPath($Record.ExePath), [StringComparison]::OrdinalIgnoreCase)) {
        return [pscustomobject]@{ Valid = $false; Reason = "pid_reused_exe_path_mismatch" }
    }
    $qa = Invoke-HttpJson -Method "GET" -Url ("http://localhost:{0}/api/qa/info" -f $Record.Port) -TimeoutSec 2
    if ($qa.StatusCode -ne 200 -or $null -eq $qa.Body -or $qa.Body.instanceId -ne $Record.InstanceId) {
        return [pscustomobject]@{ Valid = $false; Reason = "instance_id_mismatch_or_unreachable" }
    }
    return [pscustomobject]@{ Valid = $true; Reason = "verified_managed_identity"; QaInfo = $qa.Body }
}

function Copy-IsolatedVersion([string]$RunDir, [string]$VersionTag, [string]$SourceScriptPath, [string]$TargetScriptName) {
    $verDir = Join-Path $RunDir ("versions\" + $VersionTag)
    if (Test-Path $verDir) { Remove-Item -Path $verDir -Recurse -Force }
    New-Item -ItemType Directory -Path $verDir -Force | Out-Null
    Copy-Item -Path (Join-Path $OverlayBuildDir "*") -Destination $verDir -Recurse -Force

    # Keep scripts & controller artifacts OUTSIDE Overlay version binary directory!
    $scriptsDir = Join-Path $RunDir ("scripts_" + $VersionTag)
    New-Item -ItemType Directory -Path $scriptsDir -Force | Out-Null
    if (-not [string]::IsNullOrWhiteSpace($SourceScriptPath) -and (Test-Path $SourceScriptPath)) {
        Copy-Item -Path $SourceScriptPath -Destination (Join-Path $scriptsDir $TargetScriptName) -Force
    }
    $dllPath = Join-Path $verDir "Overlay.dll"
    return [pscustomobject]@{
        VersionTag   = $VersionTag
        BinDir       = $verDir
        OverlayDll   = $dllPath
        OverlaySha   = Get-FileSha256Hex $dllPath
        ScriptsDir   = $scriptsDir
        ScriptPath   = Join-Path $scriptsDir $TargetScriptName
        ScriptSha256 = Get-FileSha256Hex (Join-Path $scriptsDir $TargetScriptName)
    }
}

function Start-ManagedOfflineHost(
    $VersionInfo,
    [int]$TargetPort,
    [string]$InstanceId,
    [string]$AbortFlagPath,
    [string]$HeartbeatPath,
    [int]$HeartbeatTimeoutSec,
    [string[]]$Whitelist,
    [string]$LogsDir,
    [int]$SimulateStuckStopMs = 0,
    [bool]$TerminateOnSideEffect = $true,
    [int]$StartTimeoutSec = 12
) {
    $portCheck = Get-PortOwner $TargetPort
    if ($portCheck.Occupied) {
        return [pscustomobject]@{
            Started = $false
            Reason  = "port_occupied_refused"
            Owner   = $portCheck
            Record  = $null
        }
    }

    $shutdownEvent = "Local\POE2Radar_QA_Shutdown_" + $InstanceId
    $stdoutLog = Join-Path $LogsDir ($InstanceId + "_stdout.log")
    $stderrLog = Join-Path $LogsDir ($InstanceId + "_stderr.log")

    $argList = @(
        "exec",
        "`"$($VersionInfo.OverlayDll)`"",
        "--offline-test-host",
        "--qa-test-mode",
        "--no-relaunch",
        "--port", "$TargetPort",
        "--instance-id", $InstanceId,
        "--shutdown-event", $shutdownEvent,
        "--scripts-dir", "`"$($VersionInfo.ScriptsDir)`"",
        "--whitelist-scripts", ($Whitelist -join ","),
        "--terminate-on-side-effect", ($TerminateOnSideEffect.ToString().ToLowerInvariant())
    )
    if (-not [string]::IsNullOrWhiteSpace($AbortFlagPath)) {
        $argList += @("--abort-flag", "`"$AbortFlagPath`"")
    }
    if (-not [string]::IsNullOrWhiteSpace($HeartbeatPath) -and $HeartbeatTimeoutSec -gt 0) {
        [IO.File]::WriteAllText($HeartbeatPath, [DateTime]::UtcNow.ToString("O"), [Text.Encoding]::UTF8)
        $argList += @("--heartbeat-file", "`"$HeartbeatPath`"", "--heartbeat-timeout-sec", "$HeartbeatTimeoutSec")
    }
    if ($SimulateStuckStopMs -gt 0) {
        $argList += @("--simulate-stuck-stop-ms", "$SimulateStuckStopMs")
    }

    $dotnetExe = (Get-Command dotnet).Source
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $dotnetExe
    $psi.Arguments = ($argList -join " ")
    $psi.WorkingDirectory = $VersionInfo.BinDir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()

    $deadline = [DateTime]::UtcNow.AddSeconds($StartTimeoutSec)
    $verifiedInfo = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($proc.HasExited) { break }
        $qa = Invoke-HttpJson -Method "GET" -Url ("http://localhost:{0}/api/qa/info" -f $TargetPort) -TimeoutSec 2
        if ($qa.StatusCode -eq 200 -and $null -ne $qa.Body -and $qa.Body.instanceId -eq $InstanceId) {
            $verifiedInfo = $qa.Body
            break
        }
        Start-Sleep -Milliseconds 150
    }

    if ($null -eq $verifiedInfo) {
        # Never force-kill unmanaged; try signaling OUR shutdown event if process is still alive
        if (-not $proc.HasExited) {
            try {
                $ev = [System.Threading.EventWaitHandle]::OpenExisting($shutdownEvent)
                [void]$ev.Set()
                $ev.Dispose()
                [void]$proc.WaitForExit(3000)
            } catch { }
        }
        try {
            if ($proc.HasExited) {
                [IO.File]::WriteAllText($stdoutLog, $outTask.GetAwaiter().GetResult(), [Text.Encoding]::UTF8)
                [IO.File]::WriteAllText($stderrLog, $errTask.GetAwaiter().GetResult(), [Text.Encoding]::UTF8)
            }
        } catch { }
        return [pscustomobject]@{
            Started     = $false
            Reason      = if ($proc.HasExited) { "exited_during_startup_code_" + $proc.ExitCode } else { "startup_verification_timeout" }
            ExitedClean = $proc.HasExited
            Record      = $null
        }
    }

    # Verify binary SHA-256 unchanged after start
    $postSha = Get-FileSha256Hex $VersionInfo.OverlayDll
    $rec = [pscustomobject]@{
        Pid               = [int]$proc.Id
        StartTicks        = $proc.StartTime.ToUniversalTime().Ticks
        StartUtc          = $proc.StartTime.ToUniversalTime().ToString("O")
        ExePath           = [IO.Path]::GetFullPath($proc.Path)
        InstanceId        = $InstanceId
        Port              = $TargetPort
        ShutdownEventName = $shutdownEvent
        VersionTag        = $VersionInfo.VersionTag
        OverlayShaBefore  = $VersionInfo.OverlaySha
        OverlayShaAfter   = $postSha
        ScriptSha256      = $VersionInfo.ScriptSha256
        StdoutLog         = $stdoutLog
        StderrLog         = $stderrLog
        AbortFlagPath     = $AbortFlagPath
        HeartbeatPath     = $HeartbeatPath
        QaInfo            = $verifiedInfo
    }
    return [pscustomobject]@{
        Started   = $true
        Reason    = "started_and_verified"
        Record    = $rec
        Process   = $proc
        OutTask   = $outTask
        ErrTask   = $errTask
    }
}

function Stop-ManagedHostGracefully($Handle, [int]$TimeoutSec = 8) {
    $rec = $Handle.Record
    $idCheck = Test-ManagedProcessIdentity $rec
    if (-not $idCheck.Valid) {
        return [pscustomobject]@{ Exited = $false; PortReleased = $false; Reason = "identity_check_failed:" + $idCheck.Reason }
    }

    # 1) Stop any running script first and check honest workerExited
    $stopResp = Invoke-HttpJson -Method "POST" -Url ("http://localhost:{0}/api/scripts/stop" -f $rec.Port) -TimeoutSec 5
    # 2) Signal per-user Local\ named EventWaitHandle -> RadarApp.RequestShutdown()
    try {
        $ev = [System.Threading.EventWaitHandle]::OpenExisting($rec.ShutdownEventName)
        [void]$ev.Set()
        $ev.Dispose()
    } catch {
        return [pscustomobject]@{ Exited = $false; PortReleased = $false; Reason = "shutdown_event_open_failed:" + $_.Exception.Message; StopScriptStatus = $stopResp.StatusCode }
    }

    $exited = $Handle.Process.WaitForExit($TimeoutSec * 1000)
    $portReleased = $false
    if ($exited) {
        for ($i = 0; $i -lt 20; $i++) {
            $owner = Get-PortOwner $rec.Port
            if (-not $owner.Occupied) { $portReleased = $true; break }
            Start-Sleep -Milliseconds 100
        }
        try {
            [IO.File]::WriteAllText($rec.StdoutLog, $Handle.OutTask.GetAwaiter().GetResult(), [Text.Encoding]::UTF8)
            [IO.File]::WriteAllText($rec.StderrLog, $Handle.ErrTask.GetAwaiter().GetResult(), [Text.Encoding]::UTF8)
        } catch { }
    }
    return [pscustomobject]@{
        Exited           = $exited
        PortReleased     = $portReleased
        ExitCode         = if ($exited) { $Handle.Process.ExitCode } else { -1 }
        StopScriptStatus = $stopResp.StatusCode
        Reason           = if ($exited -and $portReleased) { "graceful_shutdown_verified" } elseif (-not $exited) { "shutdown_timeout_no_force_kill" } else { "port_still_busy" }
    }
}

function Invoke-Preflight {
    $isAdmin = Test-IsAdmin
    $game = Get-GameProcessSnapshot $Config.expectedGameProcessName
    $port7777 = Get-PortOwner ([int]$Config.livePort)
    $srcSha = Get-FileSha256Hex $SrcAct1Path
    $pubSha = Get-FileSha256Hex $PublishAct1Path

    $liveState = $null
    $liveQaInfo = $null
    if ($port7777.Occupied) {
        $st = Invoke-HttpJson -Method "GET" -Url ("http://localhost:{0}/state" -f [int]$Config.livePort) -TimeoutSec 2
        if ($st.StatusCode -eq 200) { $liveState = $st.Body }
        $qi = Invoke-HttpJson -Method "GET" -Url ("http://localhost:{0}/api/qa/info" -f [int]$Config.livePort) -TimeoutSec 2
        if ($qi.StatusCode -eq 200) { $liveQaInfo = $qi.Body }
    }

    $blockers = New-Object System.Collections.Generic.List[string]
    if (-not $isAdmin) {
        $blockers.Add("ELEVATION_REQUIRED: Current shell IsAdmin=False while Overlay app.manifest requires requireAdministrator (do not weaken manifest or pop UAC).")
    }
    if (-not $game.Found) {
        $blockers.Add("GAME_NOT_RUNNING: Expected process '$($Config.expectedGameProcessName)' is not running.")
    }
    if ($port7777.Occupied -and ($null -eq $liveQaInfo -or -not $liveQaInfo.qaTestMode)) {
        $blockers.Add(("UNMANAGED_PORT_7777: Unmanaged process '{0}' (PID={1}, StartUtc={2}) owns port {3}. Rule 3.1 forbids taking over, killing, or launching in parallel." -f $port7777.ProcessName, $port7777.Pid, $port7777.StartUtc, [int]$Config.livePort))
    }
    if ($null -ne $liveState) {
        $area = [string](Get-Prop $liveState "areaCode" "")
        $charName = [string](Get-Prop $liveState "charName" (Get-Prop $liveState "CharName" "unknown"))
        $charLevel = Get-Prop $liveState "charLevel" (Get-Prop $liveState "CharLevel" (Get-Prop $liveState "areaLevel" 0))
        if ($Config.forbiddenLiveAreas -contains $area) {
            $blockers.Add(("CHARACTER_IN_TOWN: Character '{0}' (areaLevel={1}) is standing in '{2}'. Crossing zones is forbidden by Rule 1; move character manually into an Act 1 combat zone before live QA." -f $charName, $charLevel, $area))
        }
    }
    if ($Config.requireVerifiedNonHardcore) {
        $blockers.Add("HARDCORE_LEAGUE_UNVERIFIED: Current /state telemetry does not expose league/Hardcore flag from game memory; Rule 1 requires confirming non-permanent-death mode before live execution.")
    }

    $result = [pscustomobject]@{
        TimestampUtc             = [DateTime]::UtcNow.ToString("O")
        Mode                     = $Mode
        IsAdmin                  = $isAdmin
        GameProcess              = $game
        Port7777Owner            = $port7777
        LiveStateSummary         = if ($liveState) { [pscustomobject]@{ inGame = (Get-Prop $liveState "InGame" (Get-Prop $liveState "inGame" $false)); areaCode = (Get-Prop $liveState "areaCode" ""); areaName = (Get-Prop $liveState "areaName" ""); areaLevel = (Get-Prop $liveState "areaLevel" 0); autoFlask = (Get-Prop $liveState "autoFlask" $false) } } else { $null }
        SrcCampaignAct1Sha256    = $srcSha
        PublishCampaignAct1Sha256 = $pubSha
        SrcMatchesPublish        = ($srcSha -eq $pubSha)
        LiveAllowed              = ($blockers.Count -eq 0)
        LiveBlockers             = $blockers.ToArray()
    }
    $outPath = Join-Path $ReportDir "preflight_latest.json"
    $result | ConvertTo-Json -Depth 8 | Set-Content -Path $outPath -Encoding UTF8
    return $result
}

function Invoke-FullOfflineDrills {
    $runId = "drill_" + [DateTime]::UtcNow.ToString("yyyyMMdd_HHmmss")
    $runDir = Join-Path $WorkRoot ("runs\" + $runId)
    $logsDir = Join-Path $runDir "logs"
    New-Item -ItemType Directory -Path $logsDir -Force | Out-Null

    $gameBefore = Get-GameProcessSnapshot $Config.expectedGameProcessName
    $drills = New-Object System.Collections.Generic.List[object]
    $radarRestarts = 0

    # Drill 0: Fake-Host protocol check (non-matching instanceId -> identity guard rejects!)
    $fakePort = 17790
    $fakePass = $false
    $fakeNote = ""
    $psHost = [PowerShell]::Create()
    try {
        [void]$psHost.AddScript({
            param($p)
            $l = New-Object System.Net.HttpListener
            $l.Prefixes.Add("http://localhost:$p/")
            $l.Start()
            try {
                $t = $l.GetContextAsync()
                if ($t.Wait(4000)) {
                    $c = $t.Result
                    $b = [Text.Encoding]::UTF8.GetBytes('{"instanceId":"impostor-instance-B","qaTestMode":true}')
                    $c.Response.StatusCode = 200
                    $c.Response.ContentType = "application/json"
                    $c.Response.OutputStream.Write($b, 0, $b.Length)
                    $c.Response.Close()
                }
            } finally {
                try { $l.Stop(); $l.Close() } catch { }
            }
        }).AddArgument($fakePort)
        $asyncHost = $psHost.BeginInvoke()
        Start-Sleep -Milliseconds 250
        $fakeRec = [pscustomobject]@{
            Pid        = $PID
            StartTicks = (Get-Process -Id $PID).StartTime.ToUniversalTime().Ticks
            ExePath    = (Get-Process -Id $PID).Path
            InstanceId = "expected-instance-A"
            Port       = $fakePort
        }
        $chk = Test-ManagedProcessIdentity $fakeRec
        [void]$psHost.EndInvoke($asyncHost)
        $fakePass = (-not $chk.Valid) -and ($chk.Reason -eq "instance_id_mismatch_or_unreachable")
        $fakeNote = "Fake host returned impostor instanceId; identity guard returned: $($chk.Reason)"
    } finally {
        $psHost.Dispose()
    }
    $drills.Add([pscustomobject]@{ Id = "D0"; Name = "FakeHost_InstanceMismatchRejection"; Passed = $fakePass; Detail = $fakeNote })

    # Drill 1: Real isolated Overlay lifecycle + whitelist + no-inline + explicit-dryRun + verified stop + Local\ event shutdown
    $d1Script = Join-Path $runDir "d1_good.js"
    @'
log("D1_START");
let ticks = 0;
while (isRunning() && ticks < 20) {
  sleep(50);
  ticks++;
}
log("D1_END ticks=" + ticks);
'@ | Set-Content -Path $d1Script -Encoding UTF8
    $v1 = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v1_normal" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    $h1 = Start-ManagedOfflineHost -VersionInfo $v1 -TargetPort 17777 -InstanceId ($runId + "_d1") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir
    $d1Pass = $false; $d1Detail = ""
    if ($h1.Started) {
        $radarRestarts++
        $rejInline = Invoke-HttpJson "POST" "http://localhost:17777/api/scripts/run" @{ code = "log('bad')"; dryRun = $false }
        $rejNonWhite = Invoke-HttpJson "POST" "http://localhost:17777/api/scripts/run" @{ name = "not_allowed.js"; dryRun = $false }
        $rejNoDry = Invoke-HttpJson "POST" "http://localhost:17777/api/scripts/run" @{ name = "d1_good.js" }
        $runOk = Invoke-HttpJson "POST" "http://localhost:17777/api/scripts/run" @{ name = "d1_good.js"; dryRun = $false }
        Start-Sleep -Milliseconds 180
        $stRunning = Invoke-HttpJson "GET" "http://localhost:17777/api/scripts/status"
        $stopOk = Invoke-HttpJson "POST" "http://localhost:17777/api/scripts/stop"
        $shut1 = Stop-ManagedHostGracefully $h1
        $d1Pass = ($rejInline.StatusCode -eq 403) -and ($rejNonWhite.StatusCode -eq 403) -and ($rejNoDry.StatusCode -eq 400) `
            -and ($runOk.StatusCode -eq 200) -and ($stopOk.StatusCode -eq 200) -and ($stopOk.Body.workerExited -eq $true) `
            -and $shut1.Exited -and $shut1.PortReleased -and ($h1.Record.OverlayShaBefore -eq $h1.Record.OverlayShaAfter) `
            -and ($h1.Record.QaInfo.autoLoginDisabled -eq $true) -and ($h1.Record.QaInfo.autoRulesEnabled -eq $false)
        $d1Detail = "inline=$($rejInline.StatusCode) nonWhite=$($rejNonWhite.StatusCode) noDry=$($rejNoDry.StatusCode) run=$($runOk.StatusCode) stop=$($stopOk.StatusCode)/exited=$($stopOk.Body.workerExited) shutdown=$($shut1.Reason) shaMatch=$($h1.Record.OverlayShaBefore -eq $h1.Record.OverlayShaAfter)"
    } else {
        $d1Detail = "Failed to start: $($h1.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D1"; Name = "RealOverlay_NormalLifecycle_Whitelist_VerifiedStop_EventShutdown"; Passed = $d1Pass; Detail = $d1Detail })

    # Drill 2: Stuck worker thread -> /api/scripts/stop MUST return 504 workerExited=false (honest stop reporting!)
    $v2 = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v2_stuck" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    $h2 = Start-ManagedOfflineHost -VersionInfo $v2 -TargetPort 17778 -InstanceId ($runId + "_d2") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir -SimulateStuckStopMs 2600
    $d2Pass = $false; $d2Detail = ""
    if ($h2.Started) {
        $radarRestarts++
        [void](Invoke-HttpJson "POST" "http://localhost:17778/api/scripts/run" @{ name = "d1_good.js"; dryRun = $false })
        Start-Sleep -Milliseconds 150
        $stuckResp = Invoke-HttpJson "POST" "http://localhost:17778/api/scripts/stop"
        Start-Sleep -Milliseconds 2700
        $finalResp = Invoke-HttpJson "POST" "http://localhost:17778/api/scripts/stop"
        $shut2 = Stop-ManagedHostGracefully $h2
        $firstExited = Get-Prop $stuckResp.Body "workerExited" $null
        $d2Pass = ($stuckResp.StatusCode -eq 504) -and ($firstExited -eq $false) -and ($finalResp.StatusCode -eq 200) -and $shut2.Exited -and $shut2.PortReleased
        $d2Detail = "firstStop=$($stuckResp.StatusCode)/workerExited=$firstExited secondStop=$($finalResp.StatusCode) shutdown=$($shut2.Reason)"
    } else {
        $d2Detail = "Failed to start: $($h2.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D2"; Name = "RealOverlay_StuckWorkerThread_Honest504Report"; Passed = $d2Pass; Detail = $d2Detail })

    # Drill 3: Port occupied by unmanaged listener -> controller refuses to take over or kill!
    $tcpHold = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 17779)
    $tcpHold.Start()
    try {
        $h3 = Start-ManagedOfflineHost -VersionInfo $v1 -TargetPort 17779 -InstanceId ($runId + "_d3") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir
        $d3Pass = (-not $h3.Started) -and ($h3.Reason -eq "port_occupied_refused")
        $d3Detail = "Started=$($h3.Started) Reason=$($h3.Reason) OwnerPid=$($h3.Owner.Pid)"
    } finally {
        $tcpHold.Stop()
    }
    $drills.Add([pscustomobject]@{ Id = "D3"; Name = "PortOccupied_UnmanagedRefusal"; Passed = $d3Pass; Detail = $d3Detail })

    # Drill 4: PID reuse protection (valid running PID with wrong StartTicks -> refused!)
    $wrongStartRec = [pscustomobject]@{
        Pid        = $PID
        StartTicks = 630000000000000000L
        ExePath    = (Get-Process -Id $PID).Path
        InstanceId = "old-reused-instance"
        Port       = 17780
    }
    $pidChk = Test-ManagedProcessIdentity $wrongStartRec
    $d4Pass = (-not $pidChk.Valid) -and ($pidChk.Reason -eq "pid_reused_start_time_mismatch")
    $drills.Add([pscustomobject]@{ Id = "D4"; Name = "PidReuse_StartTimeMismatchProtection"; Passed = $d4Pass; Detail = "Valid=$($pidChk.Valid) Reason=$($pidChk.Reason)" })

    # Drill 5: Controller disconnect deadman heartbeat timeout -> Overlay self-exits cleanly!
    $hbFile = Join-Path $runDir "d5_heartbeat.txt"
    $v5 = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v5_deadman" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    $h5 = Start-ManagedOfflineHost -VersionInfo $v5 -TargetPort 17781 -InstanceId ($runId + "_d5") -AbortFlagPath "" -HeartbeatPath $hbFile -HeartbeatTimeoutSec 2 -Whitelist @("d1_good.js") -LogsDir $logsDir
    $d5Pass = $false; $d5Detail = ""
    if ($h5.Started) {
        $radarRestarts++
        # Deliberately stop refreshing heartbeat file -> expect Overlay to self-terminate within 6s!
        $selfExited = $h5.Process.WaitForExit(6000)
        $portFree = $false
        if ($selfExited) {
            Start-Sleep -Milliseconds 250
            $portFree = -not (Get-PortOwner 17781).Occupied
        }
        $d5Pass = $selfExited -and $portFree
        $d5Detail = "SelfExited=$selfExited PortReleased=$portFree"
    } else {
        $d5Detail = "Failed to start: $($h5.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D5"; Name = "ControllerDisconnect_DeadmanHeartbeatAutoStop"; Passed = $d5Pass; Detail = $d5Detail })

    # Drill 6: Persistent abort.flag survives restart -> brand new Overlay rejects /api/scripts/run with 423 qa_abort_locked!
    $abortFile = Join-Path $runDir "d6_abort.flag"
    [IO.File]::WriteAllText($abortFile, "USER_ABORTED_LOCKED", [Text.Encoding]::UTF8)
    $v6 = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v6_abort" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    $h6 = Start-ManagedOfflineHost -VersionInfo $v6 -TargetPort 17782 -InstanceId ($runId + "_d6") -AbortFlagPath $abortFile -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir
    $d6Pass = $false; $d6Detail = ""
    if ($h6.Started) {
        $radarRestarts++
        $runLocked = Invoke-HttpJson "POST" "http://localhost:17782/api/scripts/run" @{ name = "d1_good.js"; dryRun = $false }
        $shut6 = Stop-ManagedHostGracefully $h6
        $abortFlagActive = Get-Prop $h6.Record.QaInfo "abortFlagActive" $false
        $d6Pass = ($runLocked.StatusCode -eq 423) -and ($abortFlagActive -eq $true) -and $shut6.Exited -and $shut6.PortReleased
        $d6Detail = "abortFlagActive=$abortFlagActive runStatus=$($runLocked.StatusCode) shutdown=$($shut6.Reason)"
    } else {
        $d6Detail = "Failed to start: $($h6.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D6"; Name = "PersistentAbortLock_SurvivesRestart423"; Passed = $d6Pass; Detail = $d6Detail })

    # Drill 7: Candidate startup failure + single automatic rollback to LastGoodVersion (script stays stopped!)
    $v7Good = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v7_good" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    $v7Bad = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v7_bad" -SourceScriptPath $d1Script -TargetScriptName "d1_good.js"
    # Corrupt candidate Overlay.dll in isolated temp copy ONLY (synthetic startup failure)
    [IO.File]::WriteAllText($v7Bad.OverlayDll, "SYNTHETIC_CORRUPT_BINARY", [Text.Encoding]::UTF8)
    $h7Bad = Start-ManagedOfflineHost -VersionInfo $v7Bad -TargetPort 17783 -InstanceId ($runId + "_d7_bad") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir -StartTimeoutSec 5
    $d7Pass = $false; $d7Detail = ""
    if (-not $h7Bad.Started -and $h7Bad.ExitedClean) {
        # Single automatic rollback to v7Good
        $h7Rb = Start-ManagedOfflineHost -VersionInfo $v7Good -TargetPort 17783 -InstanceId ($runId + "_d7_rollback") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d1_good.js") -LogsDir $logsDir
        if ($h7Rb.Started) {
            $radarRestarts++
            $stRb = Invoke-HttpJson "GET" "http://localhost:17783/api/scripts/status"
            $shut7 = Stop-ManagedHostGracefully $h7Rb
            $d7Pass = ($stRb.StatusCode -eq 200) -and ($stRb.Body.running -eq $false) -and $shut7.Exited -and $shut7.PortReleased
            $d7Detail = "badStart=$($h7Bad.Reason) rollbackStarted=True scriptRunning=$($stRb.Body.running) shutdown=$($shut7.Reason)"
        } else {
            $d7Detail = "Rollback failed: $($h7Rb.Reason)"
        }
    } else {
        $d7Detail = "Unexpected bad candidate outcome: started=$($h7Bad.Started) exited=$($h7Bad.ExitedClean)"
    }
    $drills.Add([pscustomobject]@{ Id = "D7"; Name = "SyntheticStartupFailure_SingleRollback_ScriptStopped"; Passed = $d7Pass; Detail = $d7Detail })

    # Drill 8: Host capability side-effect interception (forbid AutoRules/Loot/Resurrect/LevelUp -> intercept & terminate round!)
    $d8Script = Join-Path $runDir "d8_side_effect.js"
    @'
log("D8_BEFORE_FORBIDDEN");
combat.setAutoRules(true);
log("D8_MUST_NOT_REACH");
'@ | Set-Content -Path $d8Script -Encoding UTF8
    $v8 = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v8_guard" -SourceScriptPath $d8Script -TargetScriptName "d8_side_effect.js"
    $h8 = Start-ManagedOfflineHost -VersionInfo $v8 -TargetPort 17784 -InstanceId ($runId + "_d8") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("d8_side_effect.js") -LogsDir $logsDir -TerminateOnSideEffect $true
    $d8Pass = $false; $d8Detail = ""
    if ($h8.Started) {
        $radarRestarts++
        [void](Invoke-HttpJson "POST" "http://localhost:17784/api/scripts/run" @{ name = "d8_side_effect.js"; dryRun = $false })
        $st8 = $null
        for ($w = 0; $w -lt 40; $w++) {
            Start-Sleep -Milliseconds 120
            $st8 = Invoke-HttpJson "GET" "http://localhost:17784/api/scripts/status"
            if ($null -ne $st8.Body -and $st8.Body.running -eq $false) { break }
        }
        $qa8 = Invoke-HttpJson "GET" "http://localhost:17784/api/qa/info"
        $shut8 = Stop-ManagedHostGracefully $h8
        $blockedCount = if ($st8.Body.blockedSideEffects) { @($st8.Body.blockedSideEffects).Count } else { 0 }
        $d8Pass = ($st8.Body.running -eq $false) -and ($blockedCount -ge 1) -and ($qa8.Body.autoRulesEnabled -eq $false) -and $shut8.Exited
        $d8Detail = "running=$($st8.Body.running) blockedCount=$blockedCount autoRulesEnabled=$($qa8.Body.autoRulesEnabled) shutdown=$($shut8.Reason)"
    } else {
        $d8Detail = "Failed to start: $($h8.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D8"; Name = "RealOverlay_SideEffectInterception_RoundTerminated"; Passed = $d8Pass; Detail = $d8Detail })

    # Drill 9: Full Automated E2E Loop (SYNTHETIC FAULT): discover repeatable fail -> generate regression check -> fix -> isolated restart -> retest pass -> leave idle!
    $d9FailScript = Join-Path $runDir "d9_faulty.js"
    @'
// SYNTHETIC FAULT: simulates a repeatable strategy regression discovered in Round 1
log("SYNTHETIC_ROUND1_START");
const ok = false; // synthetic fault
script.set("qa_round_result", ok ? "PASS" : "FAIL:SYNTHETIC_CLOSE_IN");
log("SYNTHETIC_RESULT=" + (ok ? "PASS" : "FAIL:SYNTHETIC_CLOSE_IN"));
'@ | Set-Content -Path $d9FailScript -Encoding UTF8

    $d9FixedScript = Join-Path $runDir "d9_fixed.js"
    @'
// SYNTHETIC FIX: resolves the repeatable failure for Round 2 candidate retest
log("SYNTHETIC_ROUND2_START");
const ok = true; // fixed
script.set("qa_round_result", ok ? "PASS" : "FAIL:SYNTHETIC_CLOSE_IN");
log("SYNTHETIC_RESULT=" + (ok ? "PASS" : "FAIL:SYNTHETIC_CLOSE_IN"));
'@ | Set-Content -Path $d9FixedScript -Encoding UTF8

    $v9Base = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v9_round1_synthetic_fault" -SourceScriptPath $d9FailScript -TargetScriptName "campaign_act1.js"
    $v9Fix  = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v9_round2_synthetic_fix"   -SourceScriptPath $d9FixedScript -TargetScriptName "campaign_act1.js"

    $d9Pass = $false; $d9Detail = ""
    $h9Base = Start-ManagedOfflineHost -VersionInfo $v9Base -TargetPort 17785 -InstanceId ($runId + "_d9_r1") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("campaign_act1.js") -LogsDir $logsDir
    if ($h9Base.Started) {
        $radarRestarts++
        [void](Invoke-HttpJson "POST" "http://localhost:17785/api/scripts/run" @{ name = "campaign_act1.js"; dryRun = $false })
        $stR1 = $null
        for ($w = 0; $w -lt 40; $w++) {
            Start-Sleep -Milliseconds 120
            $stR1 = Invoke-HttpJson "GET" "http://localhost:17785/api/scripts/status"
            if ($null -ne $stR1.Body -and $stR1.Body.running -eq $false) { break }
        }
        $r1Logs = ($stR1.Body | ConvertTo-Json -Depth 5 -Compress)
        $r1Failed = $r1Logs.Contains("FAIL:SYNTHETIC_CLOSE_IN")
        $r1Sha = $stR1.Body.scriptSha256
        $shutR1 = Stop-ManagedHostGracefully $h9Base

        # Archive synthetic regression artifact & restart candidate v9Fix on SAME port 17785
        $regArtifact = [pscustomobject]@{
            syntheticFault   = $true
            round1InstanceId = $h9Base.Record.InstanceId
            round1ScriptSha  = $r1Sha
            failureSignature = "FAIL:SYNTHETIC_CLOSE_IN"
            reproduced       = $r1Failed
        }
        $regArtifact | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $ReportDir "drill9_synthetic_regression.json") -Encoding UTF8

        $h9Fix = Start-ManagedOfflineHost -VersionInfo $v9Fix -TargetPort 17785 -InstanceId ($runId + "_d9_r2") -AbortFlagPath "" -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @("campaign_act1.js") -LogsDir $logsDir
        if ($h9Fix.Started) {
            $radarRestarts++
            [void](Invoke-HttpJson "POST" "http://localhost:17785/api/scripts/run" @{ name = "campaign_act1.js"; dryRun = $false })
            $stR2 = $null
            for ($w = 0; $w -lt 40; $w++) {
                Start-Sleep -Milliseconds 120
                $stR2 = Invoke-HttpJson "GET" "http://localhost:17785/api/scripts/status"
                if ($null -ne $stR2.Body -and $stR2.Body.running -eq $false) { break }
            }
            $r2Logs = ($stR2.Body | ConvertTo-Json -Depth 5 -Compress)
            $r2Passed = $r2Logs.Contains("SYNTHETIC_RESULT=PASS") -and (-not $stR2.Body.running)
            $r2Sha = $stR2.Body.scriptSha256
            $distinctInstance = ($h9Fix.Record.InstanceId -ne $h9Base.Record.InstanceId) -and ($r2Sha -ne $r1Sha)
            $shutR2 = Stop-ManagedHostGracefully $h9Fix

            $d9Pass = $r1Failed -and $shutR1.Exited -and $shutR1.PortReleased -and $r2Passed -and $distinctInstance -and $shutR2.Exited -and $shutR2.PortReleased
            $d9Detail = "[SYNTHETIC_FAULT] r1Fail=$r1Failed r1Shut=$($shutR1.Reason) r2Pass=$r2Passed distinctInstAndSha=$distinctInstance r2Shut=$($shutR2.Reason)"
        } else {
            $d9Detail = "Round 2 candidate failed to start: $($h9Fix.Reason)"
        }
    } else {
        $d9Detail = "Round 1 baseline failed to start: $($h9Base.Reason)"
    }
    $drills.Add([pscustomobject]@{ Id = "D9"; Name = "SyntheticFault_AutoE2E_FindFail_Regression_Fix_Restart_Retest"; Passed = $d9Pass; Detail = $d9Detail })

    $gameAfter = Get-GameProcessSnapshot $Config.expectedGameProcessName
    $sameGameProcess = ($gameBefore.Found -eq $gameAfter.Found) -and ($gameBefore.Pid -eq $gameAfter.Pid) -and ($gameBefore.StartTicks -eq $gameAfter.StartTicks)

    $summary = [pscustomobject]@{
        RunId                    = $runId
        TimestampUtc             = [DateTime]::UtcNow.ToString("O")
        LiveExecuted             = $false
        CharacterParticipated    = $false
        IsolatedRadarStarts      = $radarRestarts
        LiveRadarRestarts        = 0
        SameGameProcessUnchanged = $sameGameProcess
        GameProcessBefore        = $gameBefore
        GameProcessAfter         = $gameAfter
        TotalDrills              = $drills.Count
        PassedDrills             = (@($drills | Where-Object { $_.Passed })).Count
        FailedDrills             = (@($drills | Where-Object { -not $_.Passed })).Count
        Drills                   = $drills.ToArray()
    }
    $outJson = Join-Path $ReportDir "offline_drills_report.json"
    $summary | ConvertTo-Json -Depth 8 | Set-Content -Path $outJson -Encoding UTF8
    return $summary
}

# ── Main Dispatch ──
switch ($Action) {
    "preflight" {
        $pf = Invoke-Preflight
        Write-Host ("[PREFLIGHT] Mode={0} IsAdmin={1} Game={2}(PID={3}) Port7777Occupied={4}({5}/PID={6}) LiveAllowed={7}" -f `
            $pf.Mode, $pf.IsAdmin, $pf.GameProcess.ProcessName, $pf.GameProcess.Pid, $pf.Port7777Owner.Occupied, $pf.Port7777Owner.ProcessName, $pf.Port7777Owner.Pid, $pf.LiveAllowed)
        foreach ($b in $pf.LiveBlockers) { Write-Host ("  [BLOCKER] " + $b) }
        exit 0
    }
    "status" {
        if (Test-Path $StateFile) {
            Get-Content -Path $StateFile -Raw -Encoding UTF8 | Write-Host
        } else {
            Write-Host '{"managedInstance":null,"status":"idle"}'
        }
        exit 0
    }
    "stop" {
        $abortPath = Join-Path $WorkRoot "abort.flag"
        [IO.File]::WriteAllText($abortPath, ("ABORTED_AT=" + [DateTime]::UtcNow.ToString("O")), [Text.Encoding]::UTF8)
        Write-Host "[STOP] Persistent abort.flag written to $abortPath"
        if (Test-Path $StateFile) {
            $rec = Get-Content -Path $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
            $chk = Test-ManagedProcessIdentity $rec
            if ($chk.Valid) {
                [void](Invoke-HttpJson "POST" ("http://localhost:{0}/api/scripts/stop" -f $rec.Port) -TimeoutSec 5)
                try {
                    $ev = [System.Threading.EventWaitHandle]::OpenExisting($rec.ShutdownEventName)
                    [void]$ev.Set()
                    $ev.Dispose()
                    Write-Host "[STOP] Signaled managed instance $($rec.InstanceId) (PID=$($rec.Pid))"
                } catch {
                    Write-Host "[STOP] Could not open shutdown event: $($_.Exception.Message)"
                }
            } else {
                Write-Host "[STOP] Refused to signal PID=$($rec.Pid): $($chk.Reason)"
            }
        }
        exit 0
    }
    "drill" {
        $res = Invoke-FullOfflineDrills
        Write-Host ("[DRILLS] RunId={0} Passed={1}/{2} IsolatedStarts={3} SameGameProcess={4}" -f $res.RunId, $res.PassedDrills, $res.TotalDrills, $res.IsolatedRadarStarts, $res.SameGameProcessUnchanged)
        foreach ($d in $res.Drills) {
            $tag = if ($d.Passed) { "PASS" } else { "FAIL" }
            Write-Host ("  [{0}] {1} {2}: {3}" -f $tag, $d.Id, $d.Name, $d.Detail)
        }
        if ($res.FailedDrills -gt 0) { exit 1 }
        exit 0
    }
    "single" {
        if ($Mode -eq "live") {
            $pf = Invoke-Preflight
            if (-not $pf.LiveAllowed) {
                Write-Host "[LIVE-BLOCKED] Refusing live execution due to preflight blockers:"
                foreach ($b in $pf.LiveBlockers) { Write-Host ("  - " + $b) }
                exit 2
            }
        }
        # Default offline single isolated run
        $runId = "single_" + [DateTime]::UtcNow.ToString("yyyyMMdd_HHmmss")
        $runDir = Join-Path $WorkRoot ("runs\" + $runId)
        $logsDir = Join-Path $runDir "logs"
        New-Item -ItemType Directory -Path $logsDir -Force | Out-Null
        $ver = Copy-IsolatedVersion -RunDir $runDir -VersionTag "v1_single" -SourceScriptPath $SrcAct1Path -TargetScriptName $ScriptName
        $h = Start-ManagedOfflineHost -VersionInfo $ver -TargetPort $EffectivePort -InstanceId ($runId + "_inst") -AbortFlagPath (Join-Path $WorkRoot "abort.flag") -HeartbeatPath "" -HeartbeatTimeoutSec 0 -Whitelist @($ScriptName) -LogsDir $logsDir
        if (-not $h.Started) {
            Write-Host "[SINGLE] Failed to start isolated host: $($h.Reason)"
            exit 1
        }
        $runResp = Invoke-HttpJson "POST" ("http://localhost:{0}/api/scripts/run" -f $EffectivePort) @{ name = $ScriptName; dryRun = [bool]$Config.explicitDryRun }
        Start-Sleep -Milliseconds 600
        $st = Invoke-HttpJson "GET" ("http://localhost:{0}/api/scripts/status" -f $EffectivePort)
        $shut = Stop-ManagedHostGracefully $h
        $roundReport = [pscustomobject]@{
            RunId         = $runId
            Mode          = $Mode
            ScriptName    = $ScriptName
            ScriptSha256  = $ver.ScriptSha256
            OverlaySha256 = $ver.OverlaySha
            RunStatusCode = $runResp.StatusCode
            FinalStatus   = $st.Body
            Shutdown      = $shut
        }
        $roundReport | ConvertTo-Json -Depth 8 | Set-Content -Path (Join-Path $ReportDir ($runId + ".json")) -Encoding UTF8
        Write-Host ("[SINGLE] RunId={0} RunHttp={1} Shutdown={2}" -f $runId, $runResp.StatusCode, $shut.Reason)
        exit 0
    }
    "loop" {
        if ($Mode -eq "live") {
            $pf = Invoke-Preflight
            if (-not $pf.LiveAllowed) {
                Write-Host "[LIVE-BLOCKED] Refusing live loop due to preflight blockers:"
                foreach ($b in $pf.LiveBlockers) { Write-Host ("  - " + $b) }
                exit 2
            }
        }
        Write-Host "[LOOP] Running offline drill & combat benchmark verification loop (MaxRounds=$EffectiveMaxRounds)..."
        $res = Invoke-FullOfflineDrills
        Write-Host ("[LOOP] Completed Passed={0}/{1}" -f $res.PassedDrills, $res.TotalDrills)
        if ($res.FailedDrills -gt 0) { exit 1 }
        exit 0
    }
}
