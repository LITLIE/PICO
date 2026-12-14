# 已知问题与验收状态

## 自制模型与联机编辑 — 2026-12-14

新增功能位于当前源码。v11 包早于本次改动。自制模型限静态网格和基础色，盒形代理会把可见的门洞当作实心区域。已加载的模型和从其他房间收到的缓存共用本机预算。实际头显上的纹理、双眼显示、交互、局域网传输及大模型性能仍需新版双端验证。详见[导入指引](CustomModels.md)。

## Windows 存档隔离修复候选 — 2026-12-13

- v10 Windows Player 仍把作品固定写入工作区主槽，旧候选继续按此行为解释。当前工作树已改成新解压包默认使用自身 `UserData/Works`，并提供受控 `-WorkRoot` 兼容入口；148 项纯 C# 回归通过。
- 新源码提取已完成 Windows 构建（GUID `5626b28815da4507b680c483f3fb7cf0`）；新目录五角色回归和隔离目录两进程保存/退出/重开读取通过，正式槽不变。因此包本地数据根行为已有真实 Windows Player 证据。Android v11 已从同一冻结源构建并以匹配散列安装到 PICO，但这次未启动；完整绑定见 `TestEvidence/V11-Source-Build-Binding-20261213.json`。
- 直接可见启动遗漏受控日志参数并更新了外部 LocalLow `Player.log`；已报告、仅查元数据、未清理/恢复，后续必须使用受控启动器。见 `TestEvidence/Windows-v11-Visible-Launch-20261213.json`。PICO 佩戴运动/碰撞/菜单/WIM/性能和真实 LAN 仍未通过；50m 保持门槛。

## v11 真机候选与发布缺口 — 2026-12-13

- 当前设备已只读确认 OS fingerprint `Pico/Phoenix/PICOA8110:10/5.9.2/smartcm.1709320744:user/dev-keys` 并安装 v11 versionCode 11，设备 base.apk SHA 与工作区候选相同；firstInstallTime 和 app data 保留。安装后未启动，故所有物理 XR、头手、运动/碰撞、舒适性、性能和离线游玩结果仍未验证。
- Windows/Android 构建均绑定源码 ZIP `1FF8CF6F065A665ECABAD15F525ABF7B373C8D2A87398BB9B00FB0F80B1D5802`，两端 164 项输入都一致。148 核心、20 合成 XR、17 模型网格和 Windows 五角色/数据根回归通过；这些不构成真实 PICO 或 LAN 证据。
- 12m 真机移动、障碍物/场界、菜单/瞬移、10 次 WIM、PICO 离线保存/加载、断线恢复和 10 分钟舒适性/性能仍待佩戴测试。50m 模板仍未实现，严格保持门槛。
- APK v11 包名/versionCode 与 v2 签名通过本地元数据检查。40 行验收矩阵 SHA-256 `9CCD2209AD8E656C5983D387A38049C3EE88538933D6BAD5A89ED0F94797F30A`；只有 Windows 存档隔离范围完全通过，不能据候选装包或桌面模拟标记整版完成。

## 编辑证据记录修复 — 2026-12-13

- Windows-v10-Visible-Editing-20261213.json 已从 17 张现存截图重建。第 16 与第 17 张逐字节相同；它们不能分别证明新增对象撤销和提交后 Escape。墙状对象在提交后可见，但未读回对象数量/持久化状态，T03 保持 PARTIAL。真实 PICO、LAN 与性能仍未验收。


## v10 Windows 可见补证 — 2026-12-13 10:55 HKT

- 证据 `TestEvidence/Windows-v10-Visible-Acceptance-20261213.md` 记录候选级 T01 启动通过，以及 T16/T18/T21 的部分 Windows 本地交互。没有 PICO、LAN 或性能证据。
- 原正式作品槽 manifest/scene 散列已恢复；测试生成的 `scene.previous.json` 已移入回收站。v10 进程复核时已不存在但退出码未知；v9 独立窗口未操作。

## v10 验收历史（当前 v11 状态见上文）— 2026-12-13

- PICO 4 Enterprise A8110 / OS 5.9.2 完整 build fingerprint 已记录。versionCode 10 与 APK SHA-256 `672FF2A0F80B7ADE196339A9AE982EF47933CEE61B6A68D9D79DD2D4B5C8AE39` 在设备端匹配；保留数据更新和进程启动成功。20 秒内应用遥测为 0，真实佩戴、双眼、两手柄、移动、碰撞、舒适性和性能均未验证。
- 一次有界唤醒/重启 v10 后观察到 C# 启动回调 3/5、OpenXR instance 和短暂 session focus；应用随后 pause，0 garden callback/0 sample，Activity dump 末尾 sleeping/STOPPED。运行原因未确认；此结果不推翻用户报告的已佩戴使用正常，也不算 XR 通过。停止无人佩戴重试，等待实际头显操作。
- v10 Windows ZIP 新目录解压、脚本回归和可见 GUI 检查已有记录；T01 对该非最终 Windows 候选通过，任务/撤销/保存加载检查只补充为部分证据。真实 PC↔PICO Wi-Fi LAN 未测。v10 启动显示 Offline graybox 且本次未出现系统提示；v9 提示的实际触发仍未知，未操作提示或修改防火墙。
- v10 归档源码的 162 项 Unity 输入与 Windows/Android 构建输入全匹配。Unity/SDK/依赖使用现有本机缓存，不代表任意新机器可无缓存重现或二进制逐字节一致。
- 12m 连续移动、障碍物/场界、菜单/瞬移、10 次 WIM、PICO 离线保存/加载、断线恢复和 10 分钟舒适性/性能仍需实际佩戴操作。50m 模板尚未实施，保持 12m 真机门槛。
- v7 日志首轮增量 Csc 含两条 `VisitorSafety` CS0103，后续 Tundra 重试和 Player 构建成功；缺 v7 源码输入清单，不能把它当可复现发布基线。详见 v10 绑定审计。

## 2026-12-13 接续状态（以下旧条目按日期解释）

- 新只读证据已确认 OS 5.9.2 / smartcm.1709320744；安装包确为 v7，设备与本地 SHA-256 一致。旧“当前未刷新设备”的描述属于 12月12日前的历史状态。
- v7 初次 Player 清单漏源后重新生成并编译成功；无当时冻结输入，仍非可复现发布基线。新漫游源码不在 v7 中。
- 新漫游源码已实现且 144 项核心检查通过；桌面 Unity 回归仍在修正夹具。新 APK、真机控制/舒适性/性能、真实局域网、50m 模板和最终交付未完成。只有完成12m真机漫游与性能验证后才新增50m，不以18m或桌面结果替代。

本文件适用于非最终候选。构建成功、Windows 自动运行、Windows staged 取景、软件模拟器和 PICO 4 真机是不同证据。

- **当前运行状态按用户报告为正常；白圈不再列作当前阻塞。** 2026-12-12 用户确认头显系统升级到 5.9.0 或更高后，已安装软件成功运行，原白圈加载问题已解决。本轮没有刷新设备/安装包信息，因此精确 OS build、APK versionCode/SHA-256、双眼/手柄、局域网和性能仍未绑定记录。旧 A8110/5.2.8 诊断只作历史证据。
- **下一轮改造计划已落盘。** `Documents/Next-Iteration-Plan.md` 先安排 1:1 连续移动竖切片，再做 12m 小院模型和内容精修，之后才试验带新 templateId/版本的 18m×18m 模板。不会用扩大地图替代原 V1 验收。
- **v7 日志的编译诊断需核实其阶段。** `Builds/PICO/Candidate/Jiangnan-PICO-GardenRoom-v7-20261211T144100Z-ARM64.apk` 存在，SHA-256 为 `C00C01FA97BF3F45BC7F5D77B29886A3E269BB8296F2695255A3370F157B47D7`。`Logs/PicoGardenRoomBuild/Build-v7.log` 同时含有 `Build Finished, Result: Success.` 与 `SpaceAuthority.cs` 中 `VisitorSafety` CS0103 诊断。仅凭日志目前不能判定该诊断是否来自最终构建；保留 APK 并在下一发布基线用干净源码构建消除疑问。

- **旧真机诊断不能代表当前系统。** 2026-12-11 ADB 查询记录 PICO 4 Enterprise A8110 / OS 5.2.8，并在当时的 CleanProbe/v6 运行中未观测到应用 XR 遥测。用户于 2026-12-12 报告升级至 >=5.9.0 后应用已正常运行。旧诊断保留为版本历史；当前组合仍需绑定精确 OS/APK，并完成双眼/手柄、坐姿可达性、PC↔PICO、性能与温升等验收。详见历史报告 `TestEvidence/PhysicalPicoGardenCandidate-20261211T102617162Z.json`、`TestEvidence/PhysicalPicoCleanProbe-20261211-Interpretation.md` 与 `TestEvidence/Pico-A8110-528-SdkCompatibility-20261210.md`。
- **v6 正式 APK 的软件模拟器截图发现 VR 菜单文字水平镜像，长按钮/状态文字重叠。** 一次 Test Server `controller/right` 点击实际触发了从第 1 页到第 2 页的分页变化，说明正式 APK 可以收到该模拟器输入，但文字问题仍使该版本不适合被称为 VR UI 通过。修复需要新的 APK 与同源 Windows/源码候选及重新验证。具体原始前后截图与边界见 `TestEvidence/PicoGardenRoomEmulator/V6-GuestTap-20261210.md`。
- **v7 后续源码/构建与早先 v6 阻塞记录需区分。** 2026-12-10/11 的 v6 后修复源码曾因 Editor entitlement 阻塞；之后工作区出现 v7 Android APK/构建日志。需要用同一源码快照构建 Windows 与 Android，确认日志诊断归属并生成对应 BUILD_INFO/散列，不能用 v6 包替新源码背书。见 `TestEvidence/PostV6-SourceStatus.md` 及 `Logs/PicoGardenRoomBuild/Build-v7.log`。
- **双条件源码编译不是 Unity 构建。** `UnitySourceRoslynAudit-20261211T052700000Z.json`（SHA-256 `39A981FF17DA4A555B42E6F5DF6797707B5E31B1F6DD890BF9F39027349F9C23`）记录 Windows Mono 与 Android IL2CPP 条件分支均仅在内存中编译，0 个 Error、各 1 个隐藏 CS8019；没有启动 Unity、Player、IL2CPP、ADB、模拟器或设备。该证据不能替代真实 Unity 导入/构建或 APK 安装。
- **真实头显尚无 XR 通过。** CleanProbe 在 A8110 / OS 5.2.8 上运行 Unity 并输出 13 个遥测样本，但始终未出现 XR display/input providers、stereo 或头手追踪。随后安装的非最终 Garden v6 APK（SHA-256 `E3FB3FD51CF873516C40E398ACDAD4925E2F9899BF15D7E067124377E2411AD6`）返回 `Status: ok`，PID `26857` 在 10 次采样中保持；日志只记录 IL2CPP `JNI_OnLoad` 和 `4320x2160` SurfaceView 创建/销毁序列，没有应用侧 XR telemetry 或具体 XR 错误。原始 Activity dump 的目标 Hist Activity block 是 `state=STOPPED stopped=true`、`visible=true sleeping=true`，stack `isSleeping=true`；整份 dump 的全局 `ResumedActivity:` 字样不代表该目标 Activity resumed。此运行仅证明安装和进程存活。没有人眼立体/控制器确认。该 APK 不含当前 PXR 注册修复，不能代替修复构建测试。证据：`TestEvidence/PhysicalPicoGardenCandidate-20261211T102617162Z.json` 和关联 `Logs/PhysicalPicoGardenCandidate/20261211T102617162Z/`。
- **CleanProbe runner 首次报告的清理字段不完整。** 首次报告将预期的 `pidof` exit code 1 当作异常，导致 `cleanup=null`；随后独立 guarded cleanup 已确认应用 PID 消失、ADB server 未改变。修正版 runner 已标记安装/启动/force-stop 为写操作，并保留非零原始输出，但修正版尚未重跑。
- **白圈的历史诊断（已由用户报告后续解决）。** 2026-12-11 CleanProbe 在旧 5.2.8 设备诊断中没有 XR display/input provider；当时的 v6 设备截图处于睡眠/显示关闭状态，不能代表镜片内活动画面。2026-12-12 用户报告 OS 升级到 >=5.9.0 后软件已正常运行。因此不再把白圈列为当前未解决问题；历史根因分析不覆盖升级后的运行状态。见 `PhysicalPicoCleanProbe-20261211-Interpretation.md`。
- **历史 CleanProbe 构建含 PICO 回调异常。** `PXR_BuildProcessor.OnPreprocessBuild` 因 `Unity.XR.PXR.Settings` 未注册抛出 `NullReferenceException`，旧 wrapper 却接受后续 `Build Finished, Result: Success.`。当前 Android 构建入口已补注册校验、拒绝 `BuildReport.totalErrors` 和异常日志；20/20 离线门禁通过，Android/Windows Editor 源码内存编译也通过。必须取得合法 Unity 授权后重建，不能用旧 APK验证源码修复。
- SpaceOS 6.3.0 软件模拟器是 x86_64 Guest，通过 ARM64 转译。精确 v6 APK 已安装并冷启动，观察到 Unity 引擎日志、园林/OpenXR 场景回调和 Guest XR 标记；未验证手柄实际输入、头显画面质量或性能。旧 v4 仅观察到 Activity / IL2CPP JNI 启动；旧 v5 在安装前停止，保留为历史记录。
- PC↔软件模拟器已用独立 x86_64 非 XR 诊断 APK 验证生产协议的 20+20 提交、断线冻结和重连快照一致；传输为 ADB reverse loopback。此结果不验证 ARM64 园林 APK 的实际联机 UI、XR 手柄操作或真实 Wi-Fi 局域网。ACK 时间只属于该诊断环境。
- 外部写入记录：厂商模拟器曾在 C: 登记本地 gRPC 临时文件；一次绕过受控启动器的 Windows 可见运行还更新了默认 LocalLow `Player.log`。均已报告，未自行清理或修改外部文件。后续 Windows 运行使用工作区受控启动器，不能据路径重定向声称引擎/驱动完全无外写。
- 任务使用真实月洞轮廓的保守内接近似、墙厚和米制遮挡代理，不是逐像素可见性计算。放置、站立安全和对象选择使用独立代理；部分可见门洞不保证可通行，亭台或植被边缘的保守代理可能比网格更大。
- 作品槽和上次成功保存的备份以单机或主机为写入方。IPv4 局域网房间仅支持一个参与端；不要跨公网暴露端口或启用端口转发。不自动合并旧离线副本，不兼容协议/目录版本不同的检查点。
- 原生 CJK 字体随包，许可证随包；实际 PICO 像素与 VR 字号仍需设备检查。AI 辅助程序化建模不是学生独立手工制作，课程披露见 `AI_Use.md`。
- v11 及更早版本仅使用内置资源。当前源码可在 PC 端转换静态 GLB 等格式，再由运行中的编辑器载入。任意开洞、实时雕刻、流体和完整天气仍属后续功能。
