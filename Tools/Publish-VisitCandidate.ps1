[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$ws=[IO.Path]::GetFullPath('D:\VR_PICO').TrimEnd('\')
$run=[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')
$dest=Join-Path $ws ('Releases\Checkpoints\Garden-v9-NONFINAL-'+$run)
$utf8=[Text.UTF8Encoding]::new($false)
$sourceCheckpoint='Releases/Checkpoints/Source-NONFINAL-20261212T171025126Z'
$windowsCheckpoint='Releases/Checkpoints/Windows-NONFINAL-20261212T171142132Z'
$bind=Get-Content (Join-Path $ws 'Documents/TestEvidence/V9-Source-Build-Binding-20261213.json') -Raw|ConvertFrom-Json
if($bind.status -ne 'SOURCE_INPUTS_MATCH' -or -not $bind.syntheticSourceHashesMatchArchive){throw 'Source-binding gate has not passed.'}
if(Test-Path -LiteralPath $dest){throw 'Refusing to overwrite a candidate.'}
function Assert-Local([string]$Path){
    $p=[IO.Path]::GetFullPath($Path)
    if(-not $p.StartsWith($ws+'\',[StringComparison]::OrdinalIgnoreCase)){throw "Candidate path escaped workspace: $p"}
    while($p){if(Test-Path -LiteralPath $p){if((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked path refused: $p"}};if($p -eq $ws){break};$p=[IO.Path]::GetDirectoryName($p)}
}
function Copy-Proof([string]$From,[string]$To){
    $inputPath=Join-Path $ws $From;$output=Join-Path $dest $To
    Assert-Local $inputPath;Assert-Local $output
    if(-not(Test-Path -LiteralPath $inputPath -PathType Leaf)){throw "Missing proof: $From"}
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $output))
    if($From -eq 'Logs/NonfinalCheckpoints/Player-Normal-20261212T171425905Z.log'){
        $stream=[IO.File]::Open($inputPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
        $copy=[IO.File]::Open($output,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$stream.CopyTo($copy)}finally{$copy.Dispose();$stream.Dispose()}
        $snapshot=[ordered]@{capturedUtc=[DateTime]::UtcNow.ToString('o');source=$From;copiedSnapshot=$To;liveLog=$true;note='Read-only shared snapshot from a running Player. Source may continue changing; only the immutable snapshot hash is claimed.';snapshotSha256=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash}
        [IO.File]::WriteAllText(($output+'.snapshot.json'),($snapshot|ConvertTo-Json -Depth 4),$utf8)
    }else{
        Copy-Item -LiteralPath $inputPath -Destination $output
        if((Get-FileHash $inputPath -Algorithm SHA256).Hash -cne (Get-FileHash $output -Algorithm SHA256).Hash){throw "Copy hash mismatch: $From"}
    }
}
Assert-Local $dest
[void][IO.Directory]::CreateDirectory($dest)
$artifacts=@(
    @{from=$bind.androidApk;to='Artifacts/Jiangnan-PICO-v9-NONFINAL-ARM64.apk';sha=$bind.androidApkSha256},
    @{from=$bind.windowsZip;to='Artifacts/Jiangnan-Windows-v9-NONFINAL.zip';sha=$bind.windowsZipSha256},
    @{from=$bind.sourceArchive;to='Artifacts/SourceProject-v9-NONFINAL.zip';sha=$bind.sourceArchiveSha256}
)
foreach($file in $artifacts){Copy-Proof $file.from $file.to;if((Get-FileHash (Join-Path $dest $file.to) -Algorithm SHA256).Hash -cne $file.sha){throw 'Primary artifact hash mismatch.'}}
$evidence=@(
    'Documents/TestEvidence/V9-Source-Build-Binding-20261213.json',
    'Documents/TestEvidence/V9-Source-Build-Binding-20261213-FirstAttempt.json',
    'Documents/TestEvidence/V9-Physical-Interpretation-20261213.md',
    'Documents/TestEvidence/V9-Package-FirstAttempt-20261213.json',
    'Documents/TestEvidence/V9-Delivery-Audit-20261213.json',
    'Documents/TestEvidence/V9-Candidate-Package-20261213.json',
    'Documents/TestEvidence/Windows-v9-Visible-State-20261213.jpg',
    'Documents/TestEvidence/Windows-v9-NetworkPrompt-20261213.jpg',
    'Documents/TestEvidence/XrViewSmoke/20261212T175659083Z.json',
    'Documents/TestEvidence/XrViewSmoke/20261212T175659083Z-Garden.json',
    'Documents/TestEvidence/XrViewSmoke/20261212T175659083Z-MenuText.png',
    'Documents/TestEvidence/XrViewSmoke/20261212T175659083Z-Overview.png',
    'Documents/TestEvidence/XrViewSmoke/20261212T175659083Z-Window.png',
    'Documents/TestEvidence/V9-Continuation-State-20261213.json',
    'Documents/TestEvidence/DeviceInventory-20261212T161355258Z.json',
    'Documents/TestEvidence/ApkIntegrity-v9-20261213.json',
    'Documents/TestEvidence/VisitCore-20261213.json',
    'Documents/TestEvidence/VisitExtractedCore-20261212T171025126Z.json',
    'Documents/TestEvidence/WindowsCleanSettingsExcluded-20261212T171043662Z.json',
    'Documents/TestEvidence/PicoGardenRoomBuild-20261212T171141941Z.json',
    'Documents/TestEvidence/PhysicalPicoGarden-v9-20261212T171659354Z.json',
    'Documents/TestEvidence/PhysicalPicoGarden-v9-20261212T171958431Z.json',
    'Documents/TestEvidence/NonfinalCheckpointLaunches/Launch-Normal-20261212T171425905Z.json'
)
foreach($f in $evidence){Copy-Proof $f ('Evidence/'+[IO.Path]::GetFileName($f))}
foreach($f in Get-ChildItem (Join-Path $ws 'Documents/TestEvidence/XrViewSmoke') -File|Where-Object Name -like '20261212T170751197Z*'){
    Copy-Proof ([IO.Path]::GetRelativePath($ws,$f.FullName)) ('Evidence/XR/'+$f.Name)
}
foreach($folder in @('20261212T171659354Z','20261212T171958431Z')){
    foreach($f in Get-ChildItem (Join-Path $ws ('Logs/PicoPhysicalRuntime/'+$folder)) -File){
        Copy-Proof ([IO.Path]::GetRelativePath($ws,$f.FullName)) ('Evidence/Physical/'+$folder+'/'+$f.Name)
    }
}
foreach($f in Get-ChildItem (Join-Path $ws ($windowsCheckpoint+'/Evidence')) -Recurse -File){
    $relative=[IO.Path]::GetRelativePath((Join-Path $ws ($windowsCheckpoint+'/Evidence')),$f.FullName)
    Copy-Proof ([IO.Path]::GetRelativePath($ws,$f.FullName)) ('Evidence/WindowsCheckpoint/'+$relative)
}
foreach($name in @('SOURCE_INVENTORY.json','SourceExtractionCheck.json','SOURCE_BUILD_INFO.json','README_源码检查点.md')){
    Copy-Proof ($sourceCheckpoint+'/'+$name) ('Evidence/Source/'+$name)
}
foreach($name in @('Progress.md','Decisions.md','Environment.md','Permissions.md','KnownIssues.md','Next-Iteration-Plan.md','GardenModelSources.csv','ThirdPartyAssets.csv','AI_Use.md','UserGuide.md','Pico4Acceptance.md')){
    Copy-Proof ('Documents/'+$name) ('Documents/'+$name)
}
foreach($f in Get-ChildItem (Join-Path $ws 'References/AssetLicenses') -File){Copy-Proof ([IO.Path]::GetRelativePath($ws,$f.FullName)) ('Notices/'+$f.Name)}
foreach($name in @('Install-PicoGardenCandidate.ps1','Publish-VisitCandidate.ps1','Get-PicoDeviceInfo.ps1','AndroidBuildLogValidation.ps1')){Copy-Proof ('Tools/'+$name) ('Tools/'+$name)}
$android=Get-Content (Join-Path $ws $bind.androidBuildReport) -Raw|ConvertFrom-Json
$windows=Get-Content (Join-Path $ws $bind.windowsBuildReport) -Raw|ConvertFrom-Json
foreach($log in @($android.preparationLog,$android.buildLog,$windows.unityLog,'Logs/XrViewSmoke/Build-20261212T170751197Z.log','Logs/XrViewSmoke/Player-20261212T170751197Z.log','Logs/NonfinalCheckpoints/Player-Normal-20261212T171425905Z.log')){
    if($log){Copy-Proof $log ('Evidence/BuildLogs/'+[IO.Path]::GetFileName($log))}
}

$rows=[Collections.Generic.List[object]]::new()
$old=Import-Csv (Join-Path $ws 'Documents/TestEvidence/V1-Acceptance.csv')
$scriptedIds=@('T03','T09','T10','T11','T12','T13','T14','T15','T16','T17','T18','T19','T25','T26','T29')
$syntheticIds=@('T04','T05','T06','T07','T08','T21','T22','T23')
foreach($row in $old){
    $id=$row.case_id
    $status='NOT_EXECUTED_ON_V9_PHYSICAL_DEVICE'
    $proof='';$notes='Required active-headset or final-package acceptance has not been executed.'
    if($id -in $scriptedIds){$status='PARTIAL_V9_WINDOWS_SCRIPTED_AND_CURRENT_CORE';$proof='Evidence/WindowsCheckpoint/FreshDirectorySmoke.json;Evidence/VisitExtractedCore-20261212T171025126Z.json';$notes='Current same-source Windows Player and/or source logic only. Same-PC loopback is not PC-PICO Wi-Fi LAN or headset UI.'}
    if($id -in $syntheticIds){$status='PARTIAL_V9_SAME_SOURCE_SYNTHETIC_WINDOWS';$proof='Evidence/XR/20261212T170751197Z.json;Evidence/VisitCore-20261213.json';$notes='19 synthetic Unity Windows cases and 144 core checks; known head pose and scripted intents. Physical controllers, optics and reachability unverified.'}
    if($id -eq 'T01'){$status='PARTIAL_NEW_DIRECTORY_SCRIPTED_VISIBLE_FIREWALL_DIALOG';$proof='Evidence/WindowsCheckpoint/FreshDirectorySmoke.json;Evidence/Launch-Normal-20261212T171425905Z.json';$notes='ZIP fresh extraction and controlled launcher passed. Real visible window reached an OS network-access security prompt; it was not clicked, so full visible workflow was not verified.'}
    if($id -eq 'T02'){$status='PARTIAL_PHYSICAL_V9_UPDATE_HASH_PROCESS_ONLY';$proof='Evidence/PhysicalPicoGarden-v9-20261212T171659354Z.json;Evidence/PhysicalPicoGarden-v9-20261212T171958431Z.json';$notes='install -r success; device base.apk hash/version9 match; data retained; process stable. Awake/ON and OpenXR events on bounded relaunch but 0 app telemetry or human stereo/controller confirmation.'}
    if($id -eq 'T28'){$status='PARTIAL_CONTROLLED_WORKSPACE_PATHS';$proof='Documents/Permissions.md;Evidence/WindowsCheckpoint/FreshDirectorySmoke.json';$notes='Controlled output/temp/log paths on D:; approved Android app data on device and Unity engine external cache side effects recorded. No complete external filesystem audit.'}
    if($id -eq 'T30'){$status='PARTIAL_NONFINAL_ARTIFACT_BINDING';$proof='BUILD_INFO.json;SHA256SUMS.txt;Evidence/V9-Source-Build-Binding-20261213.json';$notes='Matching candidate artifacts and source inputs are hash-bound; final release acceptance remains incomplete.'}
    $rows.Add([pscustomobject][ordered]@{case_id=$id;requirement=$row.requirement;expected_result=$row.expected_result;status=$status;app_version='v9/m6-visit-1';build_sha256=$bind.androidApkSha256;evidence=$proof;notes=$notes})
}
$extras=@(
    @('L01','Left-stick forward/back/strafe and right-stick 30-degree snap','PARTIAL_SYNTHETIC_WINDOWS','Synthetic capsule move tested; actual controller mapping unverified.'),
    @('L02','Wall pavilion stone plants water and boundary collision','PARTIAL_CORE_AND_SYNTHETIC_WINDOWS','Swept capsule and meter-space small-step guards; physical walking unverified.'),
    @('L03','Menu miniature pause tracking loss and disconnect release gate','PARTIAL_SYNTHETIC_AND_SOURCE','Miniature/menu guards tested; human tracking loss and interruption recovery remain open.'),
    @('L04','10-minute physical performance and subjective comfort','NOT_EXECUTED','No genuine app refresh/CPU/GPU/drop sample or human comfort record.'),
    @('L05','Updated v9 package XR scene diagnostics','PARTIAL_OPENXR_STARTUP_THEN_SESSION_PAUSE','Activity resumed and OpenXR reached FOCUSED then paused. No app scene callback or telemetry sample; root cause unconfirmed.'),
    @('G01','Close model mesh materials aperture and budget','PARTIAL_WINDOWS_RENDER_AUDIT','17 shared meshes, 9/9 visual aperture rays, 177840-triangle asset-only upper bound; not GPU timing or optical quality.'),
    @('G02','Three stops observe blocker adjust recheck success reset','PARTIAL_SYNTHETIC_WINDOWS','19th runtime case passes full guide loop; actual headset workflow unverified.'),
    @('M01','Independent versioned 50m template while preserving12m/old saves','NOT_IMPLEMENTED_GATE_PENDING','User requires12m physical locomotion and performance first; gate remains open; no18m substitution.'),
    @('R01','Archive extraction and two-platform rebuild from the same inputs','PASSED_ON_THIS_MACHINE_WITH_EXISTING_CACHES','307 extraction hashes, 160 build inputs match. No clean-machine/bit-identical claim.')
)
foreach($row in $extras){$rows.Add([pscustomobject][ordered]@{case_id=$row[0];requirement=$row[1];expected_result='Evidence on exact final binaries before goal completion';status=$row[2];app_version='v9/m6-visit-1';build_sha256=$bind.androidApkSha256;evidence='Evidence/V9-Source-Build-Binding-20261213.json;Evidence/XR/20261212T170751197Z.json';notes=$row[3]})}
$rows|Export-Csv -LiteralPath (Join-Path $dest 'Acceptance-v9.csv') -Encoding utf8 -NoTypeInformation
$buildInfo=[ordered]@{
    createdUtc=[DateTime]::UtcNow.ToString('o');status='NONFINAL_PHYSICAL_ACCEPTANCE_REQUIRED';finalRelease=$false;goalComplete=$false
    sourceArchiveSha256=$bind.sourceArchiveSha256;sourceArchive='Artifacts/SourceProject-v9-NONFINAL.zip';sourceFileCount=307
    unity='2022.3.34f1c1';picoIntegration='3.4.0 e0740bf309b26a0b9adae33c506514569bfe5d38';openXr='1.14.1';xrManagement='4.4.0';xri='2.6.5';inputSystem='1.7.0'
    applicationProtocol='m6-visit-1';catalog='asset-library-3';schema=1;template='template.jiangnan.courtyard';templateVersion=1;courtyardMeters=12;expanded50mTemplate='PENDING_REQUIRED_PHYSICAL_GATE'
    android=[ordered]@{file=$artifacts[0].to;sha256=$bind.androidApkSha256;bytes=$android.apkBytes;versionCode=9;package='com.jiangnan.zhichijiangnan';architecture='arm64-v8a';backend='IL2CPP';graphics='Vulkan';colorSpace='Linear';guid=$bind.androidBuildGuid;installedHashVerified=$true;physicalAcceptance='INCOMPLETE'}
    windows=[ordered]@{file=$artifacts[1].to;sha256=$bind.windowsZipSha256;guid=$bind.windowsBuildGuid;architecture='x64';backend='Mono';picoVendorRuntimeExcluded=$true;freshDirectoryScripted='PASSED';visibleGui='BLOCKED_OS_SECURITY_DIALOG';realLan='NOT_EXECUTED'}
    sameArchiveBuildInputs=160;syntheticSourceInputsMatched=163;pureCoreChecks=144;syntheticUnityCases=19;syntheticBuildGuid=$bind.syntheticUnityBuildGuid;physicalComfort='NOT_RECORDED';physicalPerformance='NOT_RECORDED'
    reproduction='Both platforms built from this source ZIP extraction with existing inventoried caches on this machine. Vendor SDK/key/cache not redistributed. No bit-identical or arbitrary clean-machine claim.'
}
[IO.File]::WriteAllText((Join-Path $dest 'BUILD_INFO.json'),($buildInfo|ConvertTo-Json -Depth 9),$utf8)
$readme=@'
# 咫尺江南 v9 非最终候选

这是可复核的进度交付，Goal尚未完成。包含12m连续漫游/碰撞、模型近景与单人游园引导，同源APK、完整WindowsZIP、源码ZIP和真实证据。没有新增50m模板：按用户要求，先完成12m真机运动/性能门槛。

- 头显已原位更新versionCode9，base.apk散列与此APK一致，原应用数据未清空。单机先打开任务页的参考/遮挡布局，按确认；第4页为漫游与引导。左摇杆前后/侧移、右摇杆30度分段转向、左扳机瞬移、右手主键召回；菜单打开时不连续移动。三档速度/死区是原型设置，舒适性尚待人工记录。
- 第4页开始游园，按到观察位，下一站前走近金环；第3站入园复查。遮挡时定位遮挡返回沙盘，选中主要挡景物后沿原编辑操作移动，再入园复查。重置引导只清记录。成功提示是采样几何可见性，不是审美评分。
- WindowsZIP解压到D:/VR_PICO下新目录后使用其中Start-NonfinalWindowsCheckpoint.ps1。必须保留exe、Data、UnityPlayer和MonoBleedingEdge完整目录。当前测试窗口遇系统网络访问安全弹窗，需人工处理；自动代理没有点击允许/取消或修改防火墙。
- 源码ZIP提取后按附带源码说明恢复固定Unity/SDK依赖。已经在本机使用既有缓存从该提取目录重建双端，160个输入相符；不包含PICO SDK源码/缓存、私钥、用户存档，也不承诺任意无缓存新机器逐字节复现。

144核心、19Unity合成用例、17模型及门洞审计、Windows新目录和5角色脚本测试已通过。设备实际佩戴下的运动/碰撞、双眼/手柄、10次WIM、坐姿菜单、离线编辑保存、真实PC-PICO Wi-Fi LAN、10分钟性能/舒适性仍未验收。安装/进程/XR会话事件不能替代这些项目。

BUILD_INFO.json、Acceptance-v9.csv、SHA256SUMS.txt和Evidence目录分别给出版本、分级状态和原始证据。归档内旧文档/旧报告按其日期解释，当前状态以本目录BUILD_INFO和验收表为准。
'@
[IO.File]::WriteAllText((Join-Path $dest 'README_非最终候选.md'),$readme,$utf8)
$summary=@'
# v9 测试摘要

- 真实构建：Android/Windows都从同一新提取归档构建，0C#错误，Android无异常门禁失败。SDK自身警告保留在完整日志。160Unity输入与归档匹配；163合成输入匹配。独立重建是本机/既有缓存范围。
- 纯源码：144检查通过。Unity合成Windows：19用例通过，覆盖移动/墙水边界、Origin单位尺度、菜单与沙盘屏蔽、WIM、占用预览、任务权威反馈和三站游园闭环。已检查渲染图：中文方向、真实月洞门、近景表面和模型包围盒。
- Windows完整ZIP：全新目录散列解压，离线编辑/保存损坏恢复、20+20正式提交、revision40、占用/撤销/断线重连及受控入口通过。可见窗口测试止于Windows安全网络访问提示；不算完整GUI或真实LAN通过。
- 真实设备：PICO4Enterprise/A8110/OS5.9.2，v8→v9保留数据更新成功，设备APK SHA一致；应用PID持续。唤醒/重启后的OpenXR状态事件属于部分初始化证据。无应用侧场景/性能样本、无人眼或实际控制器证据，因此不宣称运动/光学/性能/舒适通过。
- 50m扩版、实际LAN和最终V1验收保留为缺项。所有非最终/未执行状态见Acceptance-v9.csv。
'@
[IO.File]::WriteAllText((Join-Path $dest 'TestSummary.md'),$summary,$utf8)
$sumPath=Join-Path $dest 'SHA256SUMS.txt'
$lines=@(foreach($f in Get-ChildItem -LiteralPath $dest -Recurse -File|Sort-Object FullName){(Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash+'  '+[IO.Path]::GetRelativePath($dest,$f.FullName).Replace('\','/')})
[IO.File]::WriteAllLines($sumPath,$lines,$utf8)
foreach($line in $lines){$sha=$line.Substring(0,64);$path=$line.Substring(66);if((Get-FileHash -LiteralPath (Join-Path $dest $path) -Algorithm SHA256).Hash -cne $sha){throw "Candidate checksum verification failed: $path"}}
$result=[ordered]@{status='NONFINAL_CANDIDATE_HASHES_VERIFIED';directory=[IO.Path]::GetRelativePath($ws,$dest).Replace('\','/');checksumEntries=$lines.Count;sourceBuildInputs=160;finalV1=$false;goalComplete=$false}
[IO.File]::WriteAllText((Join-Path $ws 'Documents/TestEvidence/V9-Candidate-Package-20261213.json'),($result|ConvertTo-Json -Depth 5),$utf8)
Write-Output ('Nonfinal v9 candidate: '+$dest)
Write-Output ('Verified checksum entries: '+$lines.Count)
