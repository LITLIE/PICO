[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ApkPath,
    [Parameter(Mandatory = $true)][string]$BuildReportPath,
    [Parameter(Mandatory = $true)][ValidateRange(1, 2100000000)][int]$VersionCode,
    [ValidateRange(10, 600)][int]$ObserveSeconds = 40,
    [switch]$CaptureExisting,
    [switch]$RelaunchExisting,
    [switch]$WakeForRuntimeTest,
    [switch]$InstallOnly,
    [int]$ExpectedInstalledVersionCode = 7,
    [string]$ExpectedInstalledApkSha256 = 'C00C01FA97BF3F45BC7F5D77B29886A3E269BB8296F2695255A3370F157B47D7',
    [string]$ExpectedSerial = 'PICO_DEVICE_SERIAL',
    [string]$ExpectedDisplayBuild = '5.9.2',
    [ValidateRange(1024,65535)][int]$ServerPort = 5038
)

$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$prefix = $workspace + '\'
$apk = [IO.Path]::GetFullPath($ApkPath)
$buildReportFile = [IO.Path]::GetFullPath($BuildReportPath)
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$adb = 'D:\unity\2022.3.34f1c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
$adbHashExpected = 'E79DC8FC3C6385192BDCCD7FF7EABE3D5C1EC292475A06B04D82759F07655982'
$taskProfile = Join-Path $workspace ('.private\pico-install-profile\' + $runId)
$androidHome = Join-Path $taskProfile '.android'
$temp = Join-Path $workspace ('.agent_tmp\pico-install\' + $runId)
$logDir = Join-Path $workspace ('Logs\PicoPhysicalRuntime\' + $runId)
$reportDir = Join-Path $workspace 'Documents\TestEvidence'
$reportPath = Join-Path $reportDir ('PhysicalPicoGarden-v' + $VersionCode + '-' + $runId + '.json')
$unityLogPath = Join-Path $logDir 'Unity-App-PID.log'
$commands = [Collections.Generic.List[object]]::new()
$server = $null
$serverOutTask = $null
$serverErrTask = $null
$ownedServer = $false
$serverOwnedListener = $false
$failure = $null
$installResult = $null
$report = [ordered]@{
    kind = 'Physical PICO candidate update or bounded XR telemetry capture; user-operated movement/comfort not synthesized'
    runId = $runId
    startedUtc = [DateTime]::UtcNow.ToString('o')
    deviceSerial = $ExpectedSerial
    expectedDisplayBuild = $ExpectedDisplayBuild
    packageName = 'com.jiangnan.zhichijiangnan'
    expectedVersionCode = $VersionCode
    expectedApkSha256 = $null
    buildReport = [IO.Path]::GetRelativePath($workspace,$buildReportFile).Replace('\','/')
    buildReportSha256 = $null
    adbPath = $adb
    adbSha256 = $null
    serverPort = $ServerPort
    serverStartedByScript = $false
    serverStoppedByScript = $false
    deviceProperties = $null
    beforePackage = $null
    install = $null
    afterPackage = $null
    launch = $null
    observationSeconds = $ObserveSeconds
    runtimeLog = [IO.Path]::GetRelativePath($workspace,$unityLogPath).Replace('\','/')
    runtimeLogSha256 = $null
    telemetrySamples = @()
    telemetrySummary = $null
    userInputSynthesized = $false
    packageUninstalled = $false
    appDataCleared = $false
    firmwareOrSettingsChanged = $false
    cleanup = $null
    commandEvidence = @()
    status = 'STARTING'
    failure = $null
}

function Assert-WorkspacePath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw "Path escaped workspace: $full" }
    $current = $full
    while ($current) {
        if (Test-Path -LiteralPath $current) {
            if ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked path: $current" }
        }
        if ($current -eq $workspace) { break }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function New-AdbProcess([string[]]$Arguments) {
    $process = [Diagnostics.Process]::new()
    $process.StartInfo.FileName = $adb
    $process.StartInfo.WorkingDirectory = $workspace
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $process.StartInfo.ArgumentList.Add([string]$argument) }
    $process.StartInfo.Environment['TEMP'] = $temp
    $process.StartInfo.Environment['TMP'] = $temp
    $process.StartInfo.Environment['USERPROFILE'] = $taskProfile
    $process.StartInfo.Environment['HOME'] = $taskProfile
    $process.StartInfo.Environment['ANDROID_SDK_HOME'] = $taskProfile
    $process.StartInfo.Environment['ANDROID_USER_HOME'] = $androidHome
    $process.StartInfo.Environment['ANDROID_ADB_LOG_PATH'] = Join-Path $logDir 'adb-client.log'
    $process.StartInfo.Environment['ANDROID_ADB_SERVER_PORT'] = [string]$ServerPort
    $process.StartInfo.Environment.Remove('ADB_SERVER_SOCKET') | Out-Null
    return $process
}

function Invoke-Adb([string[]]$Arguments,[string]$Label,[int]$TimeoutSeconds=45,[switch]$AllowFailure) {
    $full = @('-H','127.0.0.1','-P',[string]$ServerPort) + $Arguments
    $process = New-AdbProcess $full
    $started = [DateTime]::UtcNow.ToString('o')
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { $process.Kill($true); $process.WaitForExit(); throw "ADB timeout: $Label" }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $entry = [ordered]@{ label=$Label; args=$full; startedUtc=$started; endedUtc=[DateTime]::UtcNow.ToString('o'); exitCode=$process.ExitCode; stdout=$stdout.TrimEnd(); stderr=$stderr.TrimEnd(); deviceWrite=($Label -in @('install-update','force-stop','launch','wake-display')) }
        $commands.Add($entry)
        if ($process.ExitCode -ne 0 -and -not $AllowFailure) { throw "ADB $Label failed ($($process.ExitCode)): $($stderr.Trim())" }
        return [pscustomobject]@{ exitCode=$process.ExitCode; stdout=$stdout.TrimEnd(); stderr=$stderr.TrimEnd() }
    }
    finally { $process.Dispose() }
}

function Invoke-Device([string[]]$Arguments,[string]$Label,[int]$TimeoutSeconds=45,[switch]$AllowFailure) {
    $current = Invoke-Adb @('-d','get-serialno') ($Label+'-usb-guard') 15
    if ($current.stdout.Trim() -cne $ExpectedSerial) { throw "USB selector changed during $Label; observed '$($current.stdout.Trim())'." }
    Invoke-Adb (@('-s',$ExpectedSerial) + $Arguments) $Label $TimeoutSeconds -AllowFailure:$AllowFailure
}

function Get-PackageSnapshot([string]$Label) {
    $pathResult = Invoke-Device @('shell','pm','path',$report.packageName) ($Label+'-pm-path') 20 -AllowFailure
    $detailResult = Invoke-Device @('shell','dumpsys','package',$report.packageName) ($Label+'-package-details') 30 -AllowFailure
    $details = $detailResult.stdout
    $versionMatch = [regex]::Match($details,'(?m)^\s*versionCode=(?<code>\d+)')
    $nameMatch = [regex]::Match($details,'(?m)^\s*versionName=(?<name>[^\s]+)')
    $installMatch = [regex]::Match($details,'(?m)^\s*firstInstallTime=(?<time>[^\r\n]+)')
    $updateMatch = [regex]::Match($details,'(?m)^\s*lastUpdateTime=(?<time>[^\r\n]+)')
    $paths = @($pathResult.stdout -split '\r?\n' | Where-Object { $_ -match '^package:/data/app/.+/base\.apk$' })
    $hash = $null
    if ($paths.Count -eq 1) {
        $devicePath = $paths[0].Substring('package:'.Length)
        $hashResult = Invoke-Device @('shell','sha256sum',$devicePath) ($Label+'-apk-sha256') 30
        $hash = $hashResult.stdout.Trim()
    }
    [ordered]@{
        installed=($paths.Count -eq 1 -and $versionMatch.Success)
        packagePath=if($paths.Count -eq 1){$paths[0]}else{$pathResult.stdout}
        versionCode=if($versionMatch.Success){[int]$versionMatch.Groups['code'].Value}else{$null}
        versionName=if($nameMatch.Success){$nameMatch.Groups['name'].Value}else{$null}
        firstInstallTime=if($installMatch.Success){$installMatch.Groups['time'].Value.Trim()}else{$null}
        lastUpdateTime=if($updateMatch.Success){$updateMatch.Groups['time'].Value.Trim()}else{$null}
        deviceApkSha256=if($hash -match '^(?<sha>[A-Fa-f0-9]{64})\s+'){ $Matches.sha.ToUpperInvariant() }else{$null}
        packageDetailsQueryExitCode=$detailResult.exitCode
    }
}

foreach ($path in @($apk,$buildReportFile,$taskProfile,$androidHome,$temp,$logDir,$reportDir,$reportPath,$unityLogPath)) { Assert-WorkspacePath $path }
if (-not (Test-Path -LiteralPath $apk -PathType Leaf) -or -not (Test-Path -LiteralPath $buildReportFile -PathType Leaf)) { throw 'The APK and its build report are required.' }
if ($InstallOnly -and ($CaptureExisting -or $RelaunchExisting -or $WakeForRuntimeTest)) { throw '-InstallOnly cannot be combined with capture, relaunch or wake options.' }
if ((Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue).Count -gt 0) { throw "Port $ServerPort is already in use; refusing another ADB service." }
if ((Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'Unity.exe' }).Count -gt 0) { throw 'Unity Editor is still running; wait for build shutdown before device work.' }
$hash = (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash
$report.expectedApkSha256 = $hash
$report.buildReportSha256 = (Get-FileHash -LiteralPath $buildReportFile -Algorithm SHA256).Hash
$report.adbSha256 = (Get-FileHash -LiteralPath $adb -Algorithm SHA256).Hash
if ($report.adbSha256 -cne $adbHashExpected) { throw 'The inventoried Unity ADB binary changed.' }
$build = Get-Content -LiteralPath $buildReportFile -Raw | ConvertFrom-Json
if ($build.status -ne 'ANDROID_PICO_GARDEN_BUILD_PASSED_NOT_DEVICE_TESTED' -or $build.buildPipelineSuccess -ne $true -or
    $build.compilerErrors -ne 0 -or $build.versionCode -ne $VersionCode -or $build.apkSha256 -cne $hash -or
    $build.requiredPackage -cne $report.packageName) { throw 'Build report, version, package or APK hash does not match.' }

foreach ($directory in @($taskProfile,$androidHome,$temp,$logDir,$reportDir)) { [void][IO.Directory]::CreateDirectory($directory) }
try {
    $server = New-AdbProcess @('-L',"tcp:$ServerPort",'nodaemon','server')
    [void]$server.Start()
    $ownedServer=$true; $report.serverStartedByScript=$true
    $serverOutTask=$server.StandardOutput.ReadToEndAsync(); $serverErrTask=$server.StandardError.ReadToEndAsync()
    $deadline=[DateTime]::UtcNow.AddSeconds(10)
    while([DateTime]::UtcNow -lt $deadline) {
        $listeners=@(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue)
        if($listeners.Count -gt 0){
            if(@($listeners | Where-Object { $_.OwningProcess -ne $server.Id -or $_.LocalAddress -notin @('127.0.0.1','::1') }).Count -gt 0){throw 'The ADB loopback listener was captured by another process.'}
            $serverOwnedListener=$true; break
        }
        if($server.HasExited){throw 'Owned ADB server exited before listening.'}
        Start-Sleep -Milliseconds 100
    }
    if(-not $serverOwnedListener){throw 'Owned ADB server did not listen within ten seconds.'}

    $usb=Invoke-Adb @('-d','get-serialno') 'usb-only-selector' 15
    if($usb.stdout.Trim() -cne $ExpectedSerial){throw "USB selector returned '$($usb.stdout.Trim())', expected '$ExpectedSerial'."}
    $devices=Invoke-Adb @('devices','-l') 'device-list' 15
    $deviceLine=@($devices.stdout -split '\r?\n' | Where-Object { $_ -match ('^'+[regex]::Escape($ExpectedSerial)+'\s+device\b') })
    if($deviceLine.Count -ne 1){throw 'The pinned physical serial is not uniquely online.'}
    $properties=[ordered]@{}
    foreach($property in @('ro.product.manufacturer','ro.product.model','ro.build.display.id','ro.build.fingerprint','ro.build.version.incremental','ro.build.version.release','ro.build.version.sdk')){
        $value=Invoke-Device @('shell','getprop',$property) ('getprop-'+$property) 15
        $properties[$property]=$value.stdout.Trim()
    }
    if($properties['ro.product.manufacturer'] -cne 'Pico' -or $properties['ro.product.model'] -cne 'A8110' -or
        $properties['ro.build.display.id'] -cne $ExpectedDisplayBuild){throw 'Physical PICO identity/OS guard changed.'}
    $report.deviceProperties=$properties
    if($WakeForRuntimeTest){
        $wake=Invoke-Device @('shell','input','keyevent','224') 'wake-display' 20
        $report['wakeForRuntimeTest']=[ordered]@{sent=$true;action='Android KEYCODE_WAKEUP only; no controller or app UI input synthesized';stdout=$wake.stdout}
        Start-Sleep -Seconds 2
    }
    if ($CaptureExisting) {
        $installed = Get-PackageSnapshot 'current'
        $report.beforePackage = $installed
        $report.afterPackage = $installed
        if (-not $installed.installed -or $installed.versionCode -ne $VersionCode -or $installed.deviceApkSha256 -ne $hash) { throw 'Existing candidate hash/version guard failed.' }
        $report.launch = [ordered]@{ status='NOT_LAUNCHED_BY_CAPTURE_EXISTING'; applicationPid=$null; pidStable=$false }
        if($RelaunchExisting){
            if($WakeForRuntimeTest){
                [void](Invoke-Device @('shell','input','keyevent','224') 'wake-display' 20)
            }
            [void](Invoke-Device @('shell','am','force-stop',$report.packageName) 'force-stop' 20)
            $relaunch=Invoke-Device @('shell','am','start','-W','-n',($report.packageName+'/com.unity3d.player.UnityPlayerActivity')) 'launch' 60
            $report.launch=[ordered]@{status='RELAUNCHED_EXISTING_VERIFIED_PACKAGE';exitCode=$relaunch.exitCode;stdout=$relaunch.stdout;applicationPid=$null;pidStable=$false}
        }
    }
    else {
    $before=Get-PackageSnapshot 'before'
    $report.beforePackage=$before
    if(-not $before.installed -or $before.versionCode -ne $ExpectedInstalledVersionCode){throw 'Installed baseline version does not match the explicit update guard.'}
    if($before.deviceApkSha256 -ne $ExpectedInstalledApkSha256){throw 'Installed base.apk hash changed from the explicit audited baseline.'}
    if($VersionCode -le $before.versionCode){throw 'Update versionCode must advance the current installed package.'}
    if ($InstallOnly) {
        $running=Invoke-Device @('shell','pidof',$report.packageName) 'pre-install-app-pid' 20 -AllowFailure
        $report['preInstallProcess']=[ordered]@{pidOutput=$running.stdout.Trim();exitCode=$running.exitCode}
        if (-not [string]::IsNullOrWhiteSpace($running.stdout)) { throw 'The current app process is running; refusing an install-only update that could interrupt it.' }
    }
    $installResult=Invoke-Device @('install','-r',$apk) 'install-update' 240
    if($installResult.stdout -notmatch '(?m)^Success\s*$'){throw 'ADB did not return the exact install Success marker.'}
    $report.install=[ordered]@{exitCode=$installResult.exitCode;stdout=$installResult.stdout;stderr=$installResult.stderr;preserveExistingAppData=$true}
    $after=Get-PackageSnapshot 'after'
    $report.afterPackage=$after
    if(-not $after.installed -or $after.versionCode -ne $VersionCode -or $after.deviceApkSha256 -ne $hash){throw 'Installed package version or base.apk hash does not match the built candidate.'}
    if ($InstallOnly) {
        if ($after.firstInstallTime -ne $before.firstInstallTime) { throw 'The update did not preserve the original firstInstallTime.' }
        $report.launch=[ordered]@{status='NOT_LAUNCHED_INSTALL_ONLY';applicationPid=$null;pidStable=$false}
        $report.status='PHYSICAL_CANDIDATE_INSTALLED_HASH_VERIFIED_NOT_LAUNCHED'
    }
    else {
        [void](Invoke-Device @('shell','am','force-stop',$report.packageName) 'force-stop' 30)
        $launch=Invoke-Device @('shell','am','start','-W','-n',($report.packageName+'/com.unity3d.player.UnityPlayerActivity')) 'launch' 60
        $report.launch=[ordered]@{exitCode=$launch.exitCode;stdout=$launch.stdout;stderr=$launch.stderr}
    }

    }
    if ($InstallOnly) { $applicationPid=$null }
    else {
    $pidResult=Invoke-Device @('shell','pidof',$report.packageName) 'pid-after-launch' 20 -AllowFailure
    $pidText=$pidResult.stdout.Trim()
    $applicationPid=$null
    if($pidText -match '^(?<pid>\d+)(?:\s|$)'){$applicationPid=[int]$Matches.pid}
    $report.launch.applicationPid=$applicationPid
    if($null -eq $applicationPid){throw 'The updated app process was not visible after launch.'}
    $power = Invoke-Device @('shell','dumpsys','power') 'read-only-power-state' 30
    $powerFile = Join-Path $logDir 'PowerState.txt'
    [IO.File]::WriteAllText($powerFile,$power.stdout,[Text.UTF8Encoding]::new($false))
    $activity = Invoke-Device @('shell','dumpsys','activity','activities') 'read-only-activity-state' 30
    [IO.File]::WriteAllText((Join-Path $logDir 'ActivityState.txt'),$activity.stdout,[Text.UTF8Encoding]::new($false))
    $report['powerEvidence'] = [IO.Path]::GetRelativePath($workspace,$powerFile).Replace('\','/')
    $report['powerEvidenceSha256'] = (Get-FileHash -LiteralPath $powerFile -Algorithm SHA256).Hash
    $report['powerStateLines'] = @($power.stdout -split '\r?\n' | Where-Object { $_ -match 'mWakefulness=|Display Power:|mLastSleepReason=|mInteractive=' })
    $report['activityEvidence'] = [IO.Path]::GetRelativePath($workspace,(Join-Path $logDir 'ActivityState.txt')).Replace('\','/')
    $report['captureExisting'] = [bool]$CaptureExisting
    Start-Sleep -Seconds $ObserveSeconds
    $pidEnd=Invoke-Device @('shell','pidof',$report.packageName) 'pid-after-observation' 20 -AllowFailure
    $report.launch.pidAfterObservation=$pidEnd.stdout.Trim()
    $report.launch.pidStable=($pidEnd.stdout.Trim() -split '\s+') -contains [string]$applicationPid
    $logResult=Invoke-Device @('shell','logcat','-d','-v','threadtime','--pid',([string]$applicationPid)) 'pid-filtered-logcat' 60 -AllowFailure
    if($logResult.exitCode -ne 0){$logResult=Invoke-Device @('shell','logcat','-d','-v','threadtime','-s','Unity:D') 'unity-logcat-fallback' 60 -AllowFailure}
    $rawLog=$logResult.stdout
    [IO.File]::WriteAllText($unityLogPath,$rawLog,[Text.UTF8Encoding]::new($false))
    $lines=@($rawLog -split '\r?\n')
    $samples=[Collections.Generic.List[object]]::new()
    foreach($line in $lines){
        $match=[regex]::Match($line,'JIANGNAN_ACCEPTANCE_SAMPLE\s+(?<json>\{.*\})')
        if($match.Success){
            try{$samples.Add(($match.Groups['json'].Value | ConvertFrom-Json))}catch{}
        }
    }
    $report.telemetrySamples=@($samples)
    $report.runtimeLogSha256=(Get-FileHash -LiteralPath $unityLogPath -Algorithm SHA256).Hash
    $report['startupStages']=@(
        foreach($line in $lines){
            $stageMatch=[regex]::Match($line,'JIANGNAN_STARTUP_STAGE (?<stage>[A-Za-z0-9_]+).*?elapsed=(?<elapsed>[0-9.]+) splashFinished=(?<splash>True|False|true|false) scenes=(?<count>\d+)')
            if($stageMatch.Success){
                [ordered]@{
                    stage=$stageMatch.Groups['stage'].Value
                    elapsedSeconds=[double]::Parse($stageMatch.Groups['elapsed'].Value,[Globalization.CultureInfo]::InvariantCulture)
                    splashFinished=[bool]::Parse($stageMatch.Groups['splash'].Value)
                    sceneCount=[int]$stageMatch.Groups['count'].Value
                }
            }
        }
    )
    $report['gardenCallbacks']=@($lines|Where-Object {$_ -match 'JIANGNAN_GARDEN_CALLBACK'})
    $report['xrSessionPauseEvents']=@($lines|Where-Object {$_ -match 'receive PAUSE changed event|session_on_activity_pause|XR_SESSION_STATE_FOCUSED->XR_SESSION_STATE_VISIBLE'})
    $xrEvents=@($lines | Where-Object { $_ -match '(?i)XR_ERROR|OpenXR|PXR|JIANGNAN_GARDEN_CALLBACK|JIANGNAN_XR_|JIANGNAN_STARTUP_STAGE' } | Select-Object -Last 200)
    $eventPath=Join-Path $logDir 'XR-Events.txt'
    [IO.File]::WriteAllLines($eventPath,$xrEvents,[Text.UTF8Encoding]::new($false))
    $sampleCount=$samples.Count
    $trackedHeadCount=@($samples | Where-Object { $_.head.trackedAvailable -and $_.head.tracked }).Count
    $stereoCount=@($samples | Where-Object { $_.stereo }).Count
    $refresh=@($samples | Where-Object refreshRateAvailable | ForEach-Object refreshRateHz | Sort-Object -Unique)
    $gpu=@($samples | Where-Object xrGpuAvailable | ForEach-Object xrGpuMilliseconds)
    $drops=@($samples | Where-Object droppedFramesAvailable | ForEach-Object droppedFrames)
    $poses=@($samples | Where-Object { $_.head.positionAvailable } | ForEach-Object { '{0:F3},{1:F3},{2:F3}' -f $_.head.localPosition.x,$_.head.localPosition.y,$_.head.localPosition.z } | Sort-Object -Unique)
    $report.telemetrySummary=[ordered]@{
        sampleCount=$sampleCount; logcatExitCode=$logResult.exitCode; trackedHeadSamples=$trackedHeadCount; stereoSamples=$stereoCount
        distinctHeadLocalPositions=@($poses); refreshRatesHz=@($refresh); appGpuFrameTimeMsSamples=@($gpu); droppedFrameCounterSamples=@($drops)
        applicationUpdateCadenceHz=@($samples | ForEach-Object updateCadenceHz)
        cpuFrameTimeAvailableCount=@($samples | Where-Object frameTimingAvailable).Count
        note='Availability is reported per metric. Application update cadence does not equal headset refresh. No user movement or comfort value is inferred from a static pose.'
    }
    $report.status=if($report.launch.pidStable -and $sampleCount -gt 0){'PHYSICAL_UPDATE_INSTALLED_PROCESS_AND_XR_TELEMETRY_OBSERVED'}elseif($report.launch.pidStable){'PHYSICAL_UPDATE_INSTALLED_PROCESS_STABLE_TELEMETRY_UNAVAILABLE'}else{'PHYSICAL_UPDATE_INSTALLED_RUNTIME_PROCESS_NOT_STABLE'}
    }
}
catch{$failure=$_.Exception.ToString(); $report.status='PHYSICAL_UPDATE_FAILED'; $report.failure=$failure}
finally{
    if($null -ne $server -and $ownedServer){
        try{
            if(-not $server.HasExited){
                $listeners=@(Get-NetTCPConnection -State Listen -LocalPort $ServerPort -ErrorAction SilentlyContinue)
                if($serverOwnedListener -and $listeners.Count -gt 0 -and @($listeners | Where-Object OwningProcess -ne $server.Id).Count -eq 0){
                    try{[void](Invoke-Adb @('kill-server') 'stop-owned-server' 15); [void]$server.WaitForExit(5000)}catch{}
                }
                if(-not $server.HasExited){$server.Kill();$server.WaitForExit()}
            }
            $report.serverStoppedByScript=$server.HasExited
            $serverText="STDOUT`n"+$serverOutTask.GetAwaiter().GetResult()+"`nSTDERR`n"+$serverErrTask.GetAwaiter().GetResult()
            [IO.File]::WriteAllText((Join-Path $logDir 'adb-server.log'),$serverText,[Text.UTF8Encoding]::new($false))
        }catch{}
        finally{$server.Dispose()}
    }
    $report.cleanup=[ordered]@{ ownedAdbServerStopped=$report.serverStoppedByScript; appUninstalled=$false; appDataCleared=$false; appLeftRunning=($null -ne $report.launch -and $report.launch.pidStable); temporaryDirectoriesRetained=@([IO.Path]::GetRelativePath($workspace,$temp)); externalCleanupPerformed=$false }
    $report.commandEvidence=@($commands)
    $report.endedUtc=[DateTime]::UtcNow.ToString('o')
    [IO.File]::WriteAllText($reportPath,($report | ConvertTo-Json -Depth 16),[Text.UTF8Encoding]::new($false))
}
Write-Output ('Physical PICO update status: '+$report.status)
Write-Output ('Evidence: '+$reportPath)
Write-Output ('Telemetry samples: '+$report.telemetrySamples.Count)
if($failure){throw "Physical PICO update failed; see $reportPath. $failure"}
