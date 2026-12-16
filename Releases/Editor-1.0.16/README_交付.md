# 咫尺江南 1.0.16 交付

完整解压 Windows ZIP 后运行 Jiangnan.exe。PICO 配套安装 ARM64 APK，versionCode 16。Unity 源码使用 2022.3.34f1c1。

| 文件 | 用途 |
| --- | --- |
| [Windows 完整 ZIP](Jiangnan-Windows-1.0.16.zip) | 运行 PC 编辑器，附六个自制模型、灯会存档和离线转换器 |
| [PICO ARM64 APK](Jiangnan-PICO-1.0.16-ARM64.apk) | 与 PC 配套的头显软件 |
| [Unity 源码 ZIP](Jiangnan-Unity-1.0.16.zip) | 同源码工程、验证代码、原始 GLB 和转换器 |
| [操作指南](Documents/使用说明.md) | 模型导入、建路、工坊、保存与双端连接 |
| [测试报告](Documents/测试报告.md) | 规划逐项核对、构建与运行证据 |
| [PICO 人工表](Documents/PICO-1.0.16-人工验收表.md) | 真机操作和至少十分钟的持续性能记录 |
| [已知问题](Documents/编辑器-1.0.16-已知问题.md) | 系统网络提示、签名、资源和环境依赖 |
| [G1](Stages/G1/测试报告.md) / [G2](Stages/G2/测试报告.md) / [G3](Stages/G3/测试报告.md) | 前三阶段各自配套的可运行成品 |

先点「作品 → 读取灯会存档 → 确认切换」查看 26 地块、67 件物体和三件成品。演示另存于 Demo/UserData/Works/00000000000000000000000000000003，Windows 包内已经附带同份存档。

ReleaseManifest.json 和 SHA256SUMS.txt 记录产物与证据。PowerShell 可执行下列只读校验。

```powershell
.\Verify-Release.ps1 -ReleaseDirectory $PWD.Path
```
