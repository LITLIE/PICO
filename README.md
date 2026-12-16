# 咫尺江南 · 双端实时场景编辑器

版本 **1.0.16**（2026-12-16）。PC 端俯视搭建与 1:1 穿行，PICO 端佩戴沙盘与漫游，两端在局域网共同编辑同一份作品。支持 50 米开放街区、沿边铺地、路网与街坊、工坊互动和锦市灯会演示。

## 当前交付物

| 文件 | 用途 |
| --- | --- |
| [Jiangnan-Windows-1.0.16.zip](../../releases/download/v1.0.16/Jiangnan-Windows-1.0.16.zip) | PC 编辑器完整包，附六个自制模型、灯会存档、离线模型转换器 |
| [Jiangnan-PICO-1.0.16-ARM64.apk](../../releases/download/v1.0.16/Jiangnan-PICO-1.0.16-ARM64.apk) | PICO 头显配套软件，versionCode 16 |
| [Jiangnan-Unity-1.0.16.zip](../../releases/download/v1.0.16/Jiangnan-Unity-1.0.16.zip) | 同源源码工程、验证代码、原始 GLB 与转换器 |
| 各阶段产物 G1–G3 | [Release v1.0.16](../../releases/tag/v1.0.16) 附件 |

本仓库 `Releases/Editor-1.0.16/` 保留交付目录中的文档、证据与可直接入库的产物；`Project/`、`Tools/`、`Validation/` 为同源源码工程。

## 快速开始

1. **PC**：完整解压 Windows 包到新的可写目录，双击 `Jiangnan.exe`。首次启动若出现 Windows 安全中心网络访问提示，请点「允许」。
2. **看演示**：`作品 → 读取灯会存档 → 确认切换`，打开 `规划` 查看 26 块地、67 件物体与三件成品；点 `街面观察` 入场。
3. **PICO**：安装 APK，佩戴启动。菜单按住标题栏移动，短按右手主键折叠/展开，长按召回。
4. **双端联机**：PC 进「联机」页点「主持」（默认端口 `47777`）；PICO 在菜单第 3 页填写主持电脑的局域网 IPv4 和相同端口，点「加入PC」。开放世界先同步当前引用的模型，其余可在 `模型库 → 自制` 请求。共享作品由主持端保存。
5. **单机灯会**：PICO 第 7 页可独立载入锦市灯会。

接口说明：PICO 端不提供主持；PICO 作为加入方承载当前房间的共享模型库（按块传输、SHA-256 校验）。PC 端「IP」输入框只用于 PC 反过来加入另一房间，主持时无需填写。

## 自制模型

把 GLB 或带贴图的模型文件夹放进程序旁的 `Imports`，双击 `Import-Models.cmd`（需要 Node.js 18+），再回到模型库点「刷新」。每个模型约 64 MiB 解码 RGBA 贴图，头显端同时载入多件时需关注内存。详见 [Documents/CustomModels.md](Documents/CustomModels.md)。

## 目录

- `Project/` — Unity 2022.3.34f1c1 工程（`Assets/_Project`、PICO Integration SDK 3.4.0 锁定依赖）。
- `Releases/Editor-1.0.16/` — 1.0.16 交付：`Documents/`（使用说明、测试报告、人工验收表、已知问题）、`Evidence/`、`Screenshots/`、`Demo/`、`Stages/G1–G3/`、清单与校验脚本。
- `Documents/`、`Tools/`、`Validation/` — 使用说明、构建与校验脚本、核心回归用例。

## 构建与校验

- Unity 版本：**2022.3.34f1c1**。源码工程随 `Jiangnan-Unity-1.0.16.zip` 与 `Project/` 提供。
- 依赖锁定：`Project/Packages/manifest.json` 与 `packages-lock.json`。
- 构建入口：`Project/Assets/_Project/Editor/BuildAutomation.cs`。
- 离线校验：`Verify-Release.ps1`（PowerShell 7）核对 `SHA256SUMS.txt` 与清单。

## 协作约定

保留 Unity `.meta` 文件。个人签名密钥、许可证凭据、设备标识、用户数据、原始运行日志和 Unity `Library` 不进入公开提交。公开证据与文档已遮蔽设备序列号及个人用户目录。

## 许可与来源

资源来源、字体许可与 AI 使用披露见 `Documents/` 与 `References/AssetLicenses/`。六个示例模型的作者与再分发许可见 `Documents/GardenModelSources.csv`，第三方资产见 `Documents/ThirdPartyAssets.csv`。
