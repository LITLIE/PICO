# 《咫尺江南》非最终源码检查点

这份源码 ZIP 是便于继续开发的**非最终检查点**。它记录冻结时的当前源码，与较早 Windows ZIP 没有版本匹配声明；没有独立重建验证，不能据此宣称完整可复现，也不是 V1 完成版。

## 内容和边界

- ZIP 包含 Unity `Project/Assets`、`Packages`、`ProjectSettings`、`Validation`、经筛选的项目工具与当前说明/测试记录。
- ZIP 不含 Unity Library/Temp/Logs、缓存、用户作品、Imports、生成的 Builds、APK、Windows Player、SDK vendor 源/缓存/归档或模拟器安装目录。明确不包含 `Project/Library/PackageCache/com.unity.xr.picoxr@...`。
- `Packages/manifest.json` 保留 PICO Integration SDK 官方仓库和不可变 commit 坐标；实际访问 SDK 之前，开发者必须自行审阅并接受适用条款。来源包由 Unity Package Manager 按声明获取，不嵌入源码 ZIP，也不得把其源码副本转发给他人。
- 三个 vendor-script-backed Resources 设置及其 `.meta` 被排除：`PICOProjectSetting.asset`、`PXR_PlatformSetting.asset`、`PXR_ProjectSetting.asset`。`XR/Loaders/PXR_Loader.asset` 与 `XR/Settings/PXR_Settings.asset` 及 `.meta` 也排除，因为其序列化脚本 GUID 来自未随包分发的 PICO SDK。主工程保留原文件；这些排除仅作用于 ZIP staging copy。
- Unity 项目缓存会在新目录重新导入。若还需要访问 PICO Integration SDK，UPM 需要网络与用户可访问的仓库。该源码包尚未在新提取位置完整重建，因此目前不作可重建声明。

## 建议的复核步骤

1. 将 ZIP 解压到 `D:\VR_PICO` 工作区下的新目录，确认 `Project/Assets`、`Packages` 和 `ProjectSettings` 齐备。
2. 使用 Unity `2022.3.34f1c1` 打开 `Project`，让 UPM 按 manifest 解析依赖。新导入可能需要首次缓存和编译。
3. 运行解压出的 `Tools/Invoke-OfflineCoreTests.ps1 -SourceDirectory <解压根目录> -OutputReportPath <工作区内新报告>`。Windows 重建运行解压出的 `Tools/Invoke-PicoFreeWindowsBuild.ps1 -ExcludePicoGeneratedSettings -SourceProjectPath <解压根目录\Project>`；报告记录实际读取的源码散列，产物写入工作区内新的时间戳目录。
4. 在 build/report 中记录实际解析包版本、工具链、构建结果、Player/APK 哈希和运行测试证据。历史 Windows build GUID 仅供排查参考；不声明源码与相邻 Windows ZIP 版本匹配。

## 当前已知限制

- Unity Windows Player 已进行干净编译和脚本化桌面测试，但本源码归档本身还没有新提取目录重建证据。
- PICO 4 设备不可用；设备系统版本、真实追踪/手柄、PICO XR/WIM、真实 PC↔PICO LAN 和性能仍未验证。
- 场景和模块是 AI 辅助程序化灰盒占位，未满足主要模型原创完成条件；详见 `Documents/AI_Use.md`。
- M7–M8 模型导入及实时雕石、任意开洞、流体和完整天气不属于此首版检查点。

散列清单、明确排除路径和提取目录哈希检查随包保存于 `SOURCE_BUILD_INFO.json`、`SOURCE_INVENTORY.json`、`SourceExtractionCheck.json` 与 `SHA256SUMS.txt`。归档生成前后会检查被选文件的集合、长度和 SHA-256，源码变化时拒绝导出。
