# 咫尺江南 v11 非最终候选

APK 与 Windows 包是 2026-12-13 的非最终候选。它们对应当时冻结源码归档 SHA-256 `1ff8cf6f065a665ecabad15f525abf7b373c8d2a87398bb9b00fb0f80b1d5802`，两端构建输入在构建时各 164/164 项匹配。

当前仓库 `Project/` 已包含构建后的新改动，不能用来声称重现本目录的 v11 二进制。首个 Git 提交保留了 v11 冻结归档中的 Unity 输入，最新提交用于继续协作。后续请从新源码重新构建并记录新的源码及产物散列。

- [PICO APK](Artifacts/Jiangnan-PICO-v11-NONFINAL-ARM64.apk)：versionCode 11，ARM64，SHA-256 `a394440a7ce84e29d1b8d4826524909f148627d2ca57925e20bfddb874f41400`。
- [Windows 完整包](Artifacts/Jiangnan-Windows-v11-NONFINAL.zip)：SHA-256 `68b7ef225fc3c29bf3404b095d6b4ba5efd4e5fd4bb261cd760d3807e8dce36f`。
- [构建绑定和限制](BUILD_INFO.json)。

148/148 核心检查、20/20 Windows 合成 XR、17 项模型审计和 Windows 脚本回归属于冻结 v11 的记录，不证明当前源码已经构建或完成真实头显验收。v11 安装后未启动验收；真实头显交互、漫游、舒适性/性能、真实局域网和 Windows 人工可见交互仍未全部完成。

`Evidence/` 是删去原始设备盘点/安装日志并遮蔽设备序列号及个人用户目录的公开副本。历史报告里的 SHA 指向本地原始文件，公开副本的新散列由本目录清单记录。原始完整源码 ZIP 没有公开。
