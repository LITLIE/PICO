# 公开协作快照说明

本仓库由 D:\VR_PICO 中的项目与交付结果整理。Project 是上传时的最新工作区输入；Releases/v11-NONFINAL 是已有 v11 候选。当前源码包含构建后改动，两者不能当成同一构建版本。

公开文本将原设备序列号替换为 PICO_DEVICE_SERIAL，将个人用户目录替换为 <USER>；原始设备盘点和安装日志、个人环境及权限记录、签名材料和缓存保留在本地。原文档中的历史审批只说明原会话，不构成对另一电脑或设备的授权。组员调用设备脚本前须用自身明确的 ExpectedSerial 参数，并核查路径/工具配置。

Evidence 目录是公开副本；内部历史散列指向原始本地文件。公开文件的新散列见 Releases/v11-NONFINAL/SHA256SUMS.txt。APK 与 Windows ZIP 保持原始字节，SHA-256 已复核。当前 Project 的逐文件散列见 Project/SOURCE-SHA256SUMS.txt，并关闭 Git 文本换行转换以保留字节。

初始提交保留 v11 归档的 Unity 输入（Git 曾对 BuildAutomation.cs 中三处 CRLF 作 LF 标准化，语义内容一致）；后续提交保存最新工作区。原始 v11 完整源码 ZIP 因带设备标识及机器运行记录未公开；其散列仍用于指明 v11 二进制的冻结构建来源。
