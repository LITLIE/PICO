# 《咫尺江南》v11 非最终候选

这是 2026-12-13 构建的团队协作检查点，**不是最终发布版**。APK、Windows ZIP 和 Unity 工程源文件来自同一份冻结源码归档；Android 与 Windows 构建输入各 164/164 项匹配。完整原始源码归档 SHA-256：$sourceHash。本仓库直接保存其 Unity Project/Assets、Project/Packages 与 Project/ProjectSettings 输入，不公开包含本机/设备标识及原始日志的归档副本。

## 文件

- APK：[Jiangnan-PICO-v11-NONFINAL-ARM64.apk](Artifacts\Jiangnan-PICO-v11-NONFINAL-ARM64.apk)，versionCode 11，ARM64，SHA-256 $apkHash。
- Windows 完整包：[Jiangnan-Windows-v11-NONFINAL.zip](Artifacts\Jiangnan-Windows-v11-NONFINAL.zip)，SHA-256 $winHash。
- 版本与验证范围：[BUILD_INFO.json](BUILD_INFO.json)。

验证通过项仅覆盖源码核心检查 148/148、Windows 合成 XR 检查 20/20、17 项模型审计、五个 Windows 脚本角色及跨进程存档恢复。头显版本次已安装但没有启动；实际头显交互、移动/碰撞、舒适性/性能、PICO 离线验收、PC↔PICO 实际局域网和 Windows 人工可见交互仍未完成。只有 Windows 存档隔离用例完整通过，其余 V1 验收不得视为完成。

APK 使用当前候选的 Android 开发签名；上线或后续覆盖安装前需确认小组正式签名策略。请以此目录 SHA256SUMS.txt 核验两个二进制文件。
