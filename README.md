# 咫尺江南 · PICO 小组工程

Unity 工程与 v11 非最终候选交付包的协作仓库。当前主线包含可编辑的 Unity 源工程、资源来源/AI 使用披露、依赖许可，以及与源码对应的 Android APK 和 Windows 完整包。

## 开始使用

- 使用 Unity **2022.3.34f1c1** 打开 `Project`。
- 项目依赖版本见 `Project/Packages/manifest.json` 与 `packages-lock.json`；PICO Integration SDK 和 OpenXR 的版本及构建绑定记录见 `Releases/v11-NONFINAL/BUILD_INFO.json`。
- 源码和资源说明：`Documents/AI_Use.md`、`Documents/GardenModelSources.csv`、`Documents/ThirdPartyAssets.csv`、`References/AssetLicenses/`。
- 课程文化说明：`Documents/CulturalNotes.md`。

## 当前候选

`Releases/v11-NONFINAL/` 保存 2026-12-13 的 v11 候选 APK、Windows ZIP、SHA-256 和验收范围。它**不是最终发布版**：头显候选安装后没有启动验收，实际头显交互、漫游/碰撞、WIM、舒适性和性能、真实 PC↔PICO 局域网仍待完成；Windows 可见人工交互也只完成部分检查。详见 [`Documents/v11-acceptance-handoff.md`](Documents/v11-acceptance-handoff.md)。

当前记录范围内的源码核心回归为 148/148，Windows 合成 XR 检查为 20/20，园林网格审计 17 项通过，Windows 新目录脚本及跨进程存档检查通过。这些结果不能替代尚未完成的真实头显与真实局域网验收。

## 协作约定

提交前请核对版本与验收状态，并保留 Unity `.meta` 文件。不要提交签名密钥、许可证凭据、设备标识、本机运行日志、个人存档、Unity `Library` 或缓存。根目录 `.gitignore` 已排除常见本地生成内容和历史候选。
