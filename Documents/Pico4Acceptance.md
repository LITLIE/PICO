# PICO 4 实机验收接力

## 当前 v11 接力 — 2026-12-13

设备：PICO 4 Enterprise A8110 / serial `PICO_DEVICE_SERIAL` / OS 5.9.2 / Android 10 API 29 / fingerprint `Pico/Phoenix/PICOA8110:10/5.9.2/smartcm.1709320744:user/dev-keys`。versionCode 11 已通过 `install -r` 更新并保留应用数据；设备 base.apk SHA-256 `A394440A7CE84E29D1B8D4826524909F148627D2CA57925E20BFDDB874F41400`。安装报告 `TestEvidence/PhysicalPicoGarden-v11-20261213T085550953Z.json`；更新后只读复核 `TestEvidence/DeviceInventory-20261213T085621950Z.json`。

安装更新没有启动应用。之前 v10 的进程和无遥测启动记录不为 v11 背书。请佩戴头显、手柄连接后手动打开 v11，再开始实际用例：

|组|实际操作|必须记录|
|---|---|---|
|L01|12m 载入，左摇杆前后/侧移，右摇杆 30° 转向，松杆停止|方向、速度档、死区；Origin 1 倍和头手追踪；任何不适|
|L02|贴墙滑动，检查亭柱/屋顶、景石、竹丛、池塘、院界|碰撞、沿边滑动和越界提示；逐项实际尝试|
|L03|菜单、回沙盘、瞬移回退、追踪暂停/断线后松杆回中；10 次 WIM|菜单不移动视点、运动不改作品 revision、无坐标漂移|
|G02|游园三站与“透窗借塔”观察、遮挡说明、调整、成功、重置|可重复完成；几何可见性解释，不作审美评分|
|L04/T24|典型布局和 60 对象上限，实际连续体验至少 10 分钟|刷新率、CPU/GPU 帧时、掉帧、温升和主观舒适性；采不到的字段写未采集|
|M01|仅在上述 12m 实机门槛通过后验证独立 50m 模板|旧存档/12m 模板兼容、边界/任务/WIM/联机版本/碰撞规则与性能|

应用中遥测各字段按 available 状态分别记录；Application Update cadence 不当作头显刷新率。仅用设备已安装 v11 的 `CaptureExisting` 有界采样；只有佩戴者明确要求重启时才使用 `RelaunchExisting`。不合成头姿/手柄输入代替人工测试。

v11 Windows ZIP 与源码同源，五角色新目录脚本和包本地存档跨进程回归通过。ZIP 内附 `Start-NonfinalWindowsCheckpoint.ps1`，在 D: 新目录运行时用它启动并把受控日志/TEMP 写入工作区；可用 `-Mode Normal`。此前直接启动 EXE 被 Defender Firewall 提示挡住且写了外部默认 LocalLow Player.log 元数据，没有点击提示或改防火墙；因此 v11 人工可见编辑仍未通过。详见 `TestEvidence/Windows-v11-Visible-Launch-20261213.json`。真实 LAN 未验收；完成后再按两方向至少 20 个正式编辑、占用、撤销、保存/加载、断线恢复记录对应版本的日志与 SHA。

### 佩戴状态下的 10 分钟遥测采样

先戴好头显并手动打开已安装 v11，进入 12m 庭院的 1:1 状态。准备好后在聊天中告知“已戴好并进入院内，可以开始采样”；随后由本任务运行一次有界 `CaptureExisting`，期间按 L01/L02/L03/L04 与 G02 操作。脚本只核对已安装 versionCode 11 和 APK SHA，再采集 PID 绑定日志与最多 600 秒遥测；不安装、卸载、清数据、唤醒、重启、force-stop 或合成控制器/头姿输入。若设备显示新的 ADB 授权请求或脚本版本/散列守卫不符，停止采样并由佩戴者处理，不自动接受请求。

在 Windows PowerShell 中由本任务执行的等价命令为：

```powershell
pwsh -NoProfile -File D:\VR_PICO\Tools\Install-PicoGardenCandidate.ps1 `
  -ApkPath D:\VR_PICO\Releases\Checkpoints\Garden-v11-NONFINAL-20261213T084347050Z\Artifacts\Jiangnan-PICO-v11-NONFINAL-ARM64.apk `
  -BuildReportPath D:\VR_PICO\Releases\Checkpoints\Garden-v11-NONFINAL-20261213T084347050Z\Evidence\AndroidBuildReport.json `
  -VersionCode 11 -ExpectedSerial PICO_DEVICE_SERIAL `
  -ExpectedDisplayBuild 5.9.2 -CaptureExisting -ObserveSeconds 600
```

采样字段的可用性会分别记录；应用 Update cadence 不当作头显刷新率。温度和主观舒适度需由佩戴者记录，不能从日志推算。采样日志与本表中的人工观察一同绑定到 APK 散列。

## 历史5.2.8 / v6诊断（不代表当前设备）

设备状态：2026-12-11 已通过现有 ADB 服务稳定选中 **PICO 4 Enterprise（A8110）**，USB serial `PICO_DEVICE_SERIAL`，系统版本 `5.2.8`（Android 10 / API 29），并读取存储。并行的 MuMu emulator 行未被选中。独立 CleanProbe 和**非最终 Garden v6 候选**都已在真实头显安装；Garden APK 的 ActivityManager 启动命令成功，进程在 10/10 次样本中存活，但目标 Activity 原始状态是 `STOPPED/stopped=true/sleeping=true`，头显栈已休眠；全局 `ResumedActivity:` 文本是旧检查器的误判。PID 日志没有 Unity XR telemetry/subsystem markers。4秒后的 4320×2160 ADB 截图为全黑，配套只读 power dump 显示 display `OFF`、sleep reason `sleep_button`；这不是活跃 XR 渲染或镜片视野证据。两个包均保留安装，没有卸载或清除数据。**T02 仅部分完成，修复版 APK、T04/T20/T27 等完整实机用例仍未执行**。详情见 [CleanProbe 解释](TestEvidence/PhysicalPicoCleanProbe-20261211-Interpretation.md)、[Garden 候选实机记录](TestEvidence/PhysicalPicoGardenCandidate-20261211T102617162Z.json)、[屏幕截图记录](TestEvidence/PhysicalPicoGardenScreen-20261211T111202973Z.json)、[电源状态记录](TestEvidence/PhysicalPicoPowerState-20261211T123623502Z.json) 和 [最新设备盘点](TestEvidence/ExistingPicoAdb-20261211T100836235Z.json)。后续报告明确标注 Enterprise 型号与固件，不把结果外推为消费版 PICO 4。SpaceOS 软件模拟器不能代替头显可达性、舒适性或性能记录。保持现有头显系统，**不要为了试装升级系统**。

补充截图证据：已保存在 [Garden ADB 屏幕截图](TestEvidence/PhysicalPicoGardenScreen-20261211T111202973Z.png)（4320×2160，黑帧，SHA-256 `E28DEFB517A4E7C3EAA0E03B12840D0B8A06EFCBED658EB348B53955DF52DF93`）。这只反映约四秒启动时的 Android 主机捕获，不等同于人工透过镜片看到的画面，也没有捕捉到用户所述白色圆圈。关联报告见 [截图采集记录](TestEvidence/PhysicalPicoGardenScreen-20261211T111202973Z.json)。

状态更正：原始 Activity dump 的 Garden 目标记录为 `state=STOPPED stopped=true sleeping=true`，全局 `ResumedActivity:` 字符串不代表目标 Activity 已恢复；Power dump 同时显示 headset `Asleep`、display `OFF`、`mLastSleepReason=sleep_button`。因此 10 次 PID 存活样本只说明进程仍在，黑截图是在休眠/显示关闭时取得，不能作为活跃 XR 渲染失败证据。电源状态证据：[PhysicalPicoPowerState-20261211T123623502Z.json](TestEvidence/PhysicalPicoPowerState-20261211T123623502Z.json)，SHA-256 `048F718302E852D3089AD2846C2A4D89F1FC4CDA505D1FE280F1AE5F269A2374`。

## 先记录环境

1. 从头显设置记录型号、完整 PICO OS 版本、可用空间与两支手柄的连接状态。若使用 USB 调试，仅连接计划验收的这台设备；需要用户在头显接受调试配对。蓝牙手柄一侧若无响应先记故障，不以另一侧通过代替。
2. 用最终候选同目录的 `BUILD_INFO.json`、`SHA256SUMS.txt` 核对 APK 和 Windows ZIP。若重做或更新 APK，应重跑对应验收。开发签名的候选更新只能覆盖相同包名、同签名的早期版本；遇签名冲突不要静默卸载已有作品。
3. 先离线测试，再把 PC/PICO 放在可互通的同一受信局域网。Windows 用 `ipconfig` 查对应网卡 IPv4；应用默认 TCP `47777`，若改端口请两端一致。遇到客户端隔离或防火墙阻挡先记实际错误；不擅自修改系统规则。

## 实机用例及证据

| 组 | 操作 | 记录的实际结果 |
|---|---|---|
| T02/T04/T20/T27 | 确认没有 PC 主持；安装、启动、退出再启动。站/坐各一次，用两支手柄。沙盘新建、放置、预览取消、移动、旋转、限制缩放、复制、删、撤销、保存、重启加载 | 安装结果、完整 OS、实际头手输入、两眼与菜单。使用设备支持的截图/录像；镜像只显示一眼时另写双眼肉眼观察 |
| T05–T08/T23 | 用已知米制对象；移动、旋转、升降沙盘；切换 1:1 至少十次。合法地点瞬移与分段转向；测试池塘墙体不可落脚。联机场景让 PC 尝试将对象放进 VR 站立空间 | 每次落脚和位姿、视图坐标、双端拒绝原因、回到原沙盘位置，不出现可见漂移、重复物体或硬锁 |
| T09–T17/T25–T26 | Windows 主持、PICO 加入，各 20 条正式编辑确认；同时争用一个对象、拖动中断网、重新加入，主机退出并使用已确认离线副本。用明确错版本、端口和不可达地址复测提示 | 每条正式确认对应 revision（不要数预览）；记观察到的断线时长和对象状态、重复命令、租约、撤销作者、epoch；不宣称现场双人同时操作除非实际两人 |
| T18–T22 | 单机存档退出恢复；在受控测试数据内验证故障。重复成功/遮挡布局与重置；通过后移动遮挡物或移动眼部再检查 | 记录已验证的采样、主遮挡名称、历史状态与重查结果；捕获首次失败和改动后复验 |
| T24 | 记录空场、参考布局、60 对象预算布局、协作编辑和 10 分钟持续运行。使用当前 OS 支持且已批准的 PICO 性能工具或设备录制 | 设备/OS、布局、时长、实际刷新率及可获得的 CPU/GPU 帧时、掉帧、温度。无法获得任何一项就填“未采集” |
| T28–T30 | 核对项目控制的数据日志路径、无用户数据/私钥进入 ZIP、Windows 新目录完整启动、核对三项发布包及所有证据散列 | 权限/路径、最终证据对应的构建 GUID 和 SHA-256 |

证据格式按 `ACTION_GUIDE.md` 第 17 节；有失败就保留失败。不要把“已构建”或“能进入 Activity”标为真机已通过。本工具链只在实际证据齐备后才能标为最终 V1。

