# 咫尺江南 · PICO 小组工程

此仓库保存当前 Unity 源码、测试和构建工具、开发计划、操作说明、资源来源及已有 v11 非最终候选，供小组协作。

## 开始使用

- Unity 版本：**2022.3.34f1c1**。在 Unity Hub 中打开 Project；园林场景为 Project/Assets/_Project/Scenes/M4-PicoGardenRoom.unity。
- 依赖锁定文件：Project/Packages/manifest.json 和 packages-lock.json。
- 当前源码散列：Project/SOURCE-SHA256SUMS.txt。
- 构建与验证：Tools/、Validation/；脚本保留原 D:\VR_PICO 路径假设，其他位置使用前需调整守卫和工具路径。
- 使用说明和开发状态：Documents/UserGuide.md、Progress.md、KnownIssues.md、Next-Iteration-Plan.md。
- 资源来源、字体许可与 AI 使用披露：Documents/ 和 References/AssetLicenses/。

## 版本边界

**当前 Project 已在 v11 构建后更新，Releases/v11-NONFINAL 中 APK/Windows 包属于较早冻结源码。** 请从当前源码重新构建并重新记录输入及产物散列。首个 Git 提交保留了冻结 v11 的 Unity 输入，当前提交保留最新工作区源文件。

v11 仍是非最终候选。头显安装后没有启动本次验收，真实交互、漫游/碰撞/WIM、舒适性/性能、离线使用与真实 PC↔PICO 局域网仍待完成；Windows 人工可见操作也只完成部分。详见 [协作交接](Documents/v11-acceptance-handoff.md) 和 [候选说明](Releases/v11-NONFINAL/README.md)。

## 协作约定

保留 Unity .meta 文件。个人签名密钥、许可证凭据、设备标识、用户数据、原始运行日志和 Unity Library 不进入公开提交。公开证据与文档已遮蔽设备序列号及个人用户目录，历史记录中的旧散列仅指原始本地文件。
