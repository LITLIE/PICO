# 咫尺江南 Windows 非最终检查点

此 ZIP 是 Windows 桌面检查点，**不是 V1 正式交付，也不是 PICO 应用**。以同一候选的 `BUILD_INFO.json` 与 `Evidence` 确认实际内容和测试。PICO 4、XR/WIM、PC↔PICO 局域网和真机性能不能由此桌面包验收。模型采用 AI 辅助的 Unity 程序化建模，不可宣称独立手工制作或自行判定课程合规。

## 启动与文件

自制模型请放到解压目录的 `Imports` 子目录，双击同目录的 `Import-Models.cmd`，再在编辑器中点“刷新模型库”。转换器需要 Node.js 18 或更高版本。首次下载解析器后即可离线转换。详细步骤和限制见 [自制模型](Documents/CustomModels.md)。

1. 在 `D:\VR_PICO` 内新建一个目录并完整解压，保留 `Jiangnan.exe`、`Jiangnan_Data`、`UnityPlayer.dll`、`MonoBleedingEdge` 等全部配套文件，不要只复制 EXE。
2. 在 PowerShell 中运行解压目录里的 `Start-NonfinalWindowsCheckpoint.ps1`。该脚本只接受工作区内的路径，不设置全局环境，不修改防火墙。
3. 默认作品路径是解压目录内 `UserData\Works`，适合独立启动和测试。正常启动时传入 `-WorkRoot D:\VR_PICO\UserData\Works` 可显式打开既有工作区作品；仅传入位于 `D:\VR_PICO` 内的绝对路径。需要保存同一作品时不要同时启动多个实例。
4. 受控日志位于 `D:\VR_PICO\Logs\NonfinalCheckpoints`，每次运行的进程 TEMP/TMP 位于 `D:\VR_PICO\.agent_tmp\nonfinal-player`。Unity/驱动/系统可能有引擎管理的外部状态；这里只保证脚本可控制的路径，不宣称完整零外写。

使用工作区已有作品时，显式传入数据根：

```powershell
.\Start-NonfinalWindowsCheckpoint.ps1 -Mode Normal -WorkRoot D:\VR_PICO\UserData\Works
```

## 桌面操作

- 资产库“预览放置”→在场地点击确认；绿色为有效边界、红色为越界，重叠提示是粗代理几何说明，不是美学评分。
- 选中对象后可拖动、复制、删除、旋转、受限等比缩放；鼠标松开提交正式变换，临时预览不写正式状态。`Q/E` 旋转，`+/-` 等比缩放，`Ctrl+D` 复制，`Delete` 删除，`Ctrl+Z` 撤销，`Ctrl+S` 保存。协作撤销必须遵守权威栈顶作者规则。
- 滚轮缩放编辑相机，中键拖动平移；网格与角度吸附可切换。`Esc` 取消未提交编辑，或退出院内观察。
- 载入江南小院参考布局，可选择成功/遮挡起始布局；进入院内观察后 `WASD` 移动、按住鼠标右键转向、`PgUp/PgDn` 升降。检查任务显示样本可见数和主遮挡物，变化后必须重新检查；任务反馈不是权威审美评分。
- Windows 主持/加入界面仅是桌面中间功能。已有双 Windows 回环测试不等同于 PICO 联机或真实 LAN 验收。请勿凭本检查点声称 PICO 独立编辑/WIM 已完成。

## 存档与版本

保存/读取使用一个主作品槽和上次成功保存备份。主机/离线端可保存；加入端的共享作品由主持端管理。读取/新建会更换 epoch，取消未提交状态。先保留已有存档，再自行做破坏性实验。

外层 `BUILD_INFO.json`、`SHA256SUMS.txt` 和 `Evidence` 记录此 ZIP 的构建、散列与已执行测试。新目录解压、脚本烟测、构建成功、可见 GUI 与真机验证各有独立记录。自制模型通过电脑工具转换为 `.pmodel`，主持时会向加入者共享整个已加载模型库。
