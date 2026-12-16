# 双端编辑器阶段构建与验证的外部写入范围

依据工作区 AGENTS.md 第 2、5、7 条，申请针对本次四阶段的 Unity 正式构建、同范围故障修复重跑、解压启动和本机双 Player 回归。第一阶段冻结源码使用 `Releases/Editor-G1/Jiangnan-Unity-G1.zip` 解压后的 Project。后续阶段各自使用阶段快照中的 Project。`$stageProject` 为对应的 `D:\VR_PICO` 内工程绝对路径，`$versionCode` 顺序取 13、14、15、16。

```powershell
& 'D:\VR_PICO\Tools\Invoke-PicoFreeWindowsBuild.ps1' -ExcludePicoGeneratedSettings -SourceProjectPath $stageProject
& 'D:\VR_PICO\Tools\Invoke-PicoGardenRoomBuild.ps1' -VersionCode $versionCode -SourceProjectPath $stageProject
```

解压验证使用各阶段工作区内的 `Jiangnan.exe -logFile <工作区日志> -screen-fullscreen 0 -force-d3d11`，在独立目录验证启动。双进程同机回环使用项目的 `--room-smoke`、`--room-port`、`--work-root-smoke` 测试参数和隔离作品槽。以隐藏窗口执行，默认日志、临时副本、UPM、Bee、Gradle 和 Android 用户目录定向到 `D:\VR_PICO`。

## 所需路径与用途

- Unity 许可检查、审计、服务状态、图形驱动和 Player 设置可能更新 [已有回归清单](Unity-XrViewSmoke-Request.md) 中 15 个具体文件、3 个驱动缓存目录及 2 个注册表键。新增授权仅将这些外部位置用于上述构建与运行命令。
- Android 工具链可能在 `C:\Users\wzc\.android` 下维护 `debug.keystore`、`analytics.settings`、`repositories.cfg` 和 `cache`，在 `C:\Users\wzc\.gradle` 下维护工具链缓存，在 `C:\Users\wzc\AppData\Local\Temp\hsperfdata_wzc` 下创建 Java 进程性能文件。Java 用户首选项可能维护 `HKEY_CURRENT_USER\Software\JavaSoft\Prefs`。Unity 内置 Android SDK 可能在 `D:\unity\2022.3.34f1c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK` 下维护 `.knownPackages` 与 `package.xml`。优先重定向到工作区。

## 时间、容量与清理

每阶段 Windows 构建及验证预计 3–15 分钟，Android 预计 5–45 分钟，Unity 单次超时 90 分钟。外部日志、许可和设置预估每阶段 0–20 MiB，图形缓存约 0–100 MiB，Android/Java 额外元数据和缓存约 0–200 MiB。正常情况下 Gradle 使用 D 盘已有依赖。工作区额外占用约 2–10 GiB/阶段。完成后校验路径并清理本次创建的临时工程及测试解压目录，保留交付包、证据和已存在的工具链。工作区外状态交由 Unity、Java 与驱动自行管理，人工删除需要单独授权。

设备安装、ADB、真实局域网放行与系统策略变更均需另行确认。
