# 咫尺江南 · Unity 与 PICO 双端自由场景编辑器

用 Unity `2022.3.34f1c1` 打开本目录。园林入口为 `Assets/_Project/Scenes/M4-PicoGardenRoom.unity`。依赖由 `Packages/manifest.json` 和 `Packages/packages-lock.json` 记录，包含 PICO Integration SDK 3.4.0、OpenXR 1.14.1、XR Management 4.4.0、XR Core Utils 2.3.0、Input System 1.7.0 与 XRI 2.6.5。

PC 可在平面视图搭建场景并主持 TCP 房间，PICO 可在 1:15 沙盘编辑或进入 1:1 场景。12 米院落包含两套参考布局、三站引导和透窗借塔任务。当前源码支持 PC 转换自制静态模型并向加入端传输。v11 为较早的构建候选。自制模型和新园林内容需使用从当前源码重建的两端应用。

- `Assets/_Project/Runtime/Domain` 管理米制资产、作品规则、任务、移动和碰撞。
- `Assets/_Project/Runtime/Networking` 管理权威房间、占用、撤销、模型同步、PC 编辑与共享外观。
- `Assets/_Project/Runtime/Persistence` 管理作品、备份和存储根目录。备份作品时一并保存同级 `Models` 目录。
- `Assets/_Project/Runtime/XR` 提供头显沙盘、入园、控制器交互和菜单。

日常操作见[使用说明](../Documents/UserGuide.md)。新增自制物件见[导入指引](../Documents/CustomModels.md)。提交源文件时保留配套 `.meta`。园林外观与来源记录见 [AI 使用与模型来源](../Documents/AI_Use.md)。验证状态见[进度记录](../Documents/Progress.md)。
