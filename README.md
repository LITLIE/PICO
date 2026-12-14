# 咫尺江南 · Unity 与 PICO 实时双端自由场景编辑器

在 PC 上俯视搭建场景，另一位创作者在 PICO 沙盘中共同编辑，进入 1:1 视角检查尺度、通行和取景。PC 主持局域网房间，双方共享作品、物件占用、变换与撤销结果。首个模板是 12 m × 12 m 的江南庭院。

**当前源码已加入自制模型导入与同步。** 仓库的 v11 安装包早于此功能，需先从当前源码重建并更新两端。之后可直接追加静态物件。操作见[导入指引](Documents/CustomModels.md)，后续玩法见[扩展计划](Documents/Next-Iteration-Plan.md)。

## 开始使用

- Unity 版本：**2022.3.34f1c1**。在 Unity Hub 中打开 Project；园林场景为 Project/Assets/_Project/Scenes/M4-PicoGardenRoom.unity。
- 依赖锁定文件：Project/Packages/manifest.json 和 packages-lock.json。
- 当前源码散列：Project/SOURCE-SHA256SUMS.txt。
- 构建与验证：Tools/、Validation/；脚本保留原 D:\VR_PICO 路径假设，其他位置使用前需调整守卫和工具路径。
- 使用说明和开发状态：Documents/UserGuide.md、Progress.md、KnownIssues.md、Next-Iteration-Plan.md。
- 资源来源、字体许可与 AI 使用披露：Documents/ 和 References/AssetLicenses/。

## 添加独立的自制物件

1. 在 PC 端把每个模型和配套贴图放入 `Imports/` 下的独立目录，例如 `Imports/茶桌/茶桌.glb`。可用 GLB、glTF、FBX、OBJ、DAE、STL、PLY、3DS 的静态网格。
2. 双击 `Import-Models.cmd`，或把模型拖到该脚本图标上。工具需要 Node.js 18+，首次联网获取解析器。输出为 `UserData/Models/*.pmodel`。
3. PC 编辑器点“刷新模型库”及“预览放置”。主持时将向加入者共享整个已加载模型库。PICO 自动接收缺失物件，可在编辑页选择并放置。换机请一起保存 `UserData/Models` 与 `UserData/Works`。

## 替换内置园林物件的外观

以四柱亭 `builtin.yard.gazebo` 为例，目录规格为宽 2.4 m、高 2.8 m、深 2.4 m。

1. 将 FBX、贴图和材质导入 `Project/Assets/Art/`。项目使用 Unity 内置渲染管线。用 `Standard` 或兼容的移动端材质配置 UV 贴图，检查所有子网格的材质槽。
2. 将模型做成 [GardenPrefabs](Project/Assets/Resources/GardenPrefabs) 下的 `builtin_yard_gazebo.prefab`。也可直接放入已绑定材质的 `builtin_yard_gazebo.fbx`。同一路径只放一个模型。文件名优先按资产 ID 把点换成下划线，保留连字符，也兼容原始 ID。尺寸见 [GrayboxAssetSet.cs](Project/Assets/_Project/Runtime/Domain/GrayboxAssetSet.cs)。
3. 模型保持 Y 轴朝上。加载器按全部可见部件的外包围盒等比适配、水平居中并落地。承托面、门洞和遮挡物须按目录比例建模。支持网格、静态姿态的蒙皮网格和 LODGroup。导入模型的碰撞、刚体模拟和动画会停用。附带脚本、灯光、相机，或网格、材质、着色器无效时，控制台会给出原因并回退到原有外观。
4. 一起提交模型、贴图、材质和 `.meta`。PC 和 PICO 需用同一套资源重新构建。内置替换资源随各端安装包分发，房间同步该资产 ID 和场景改动。移除替换资源后重新加载，依次使用 `GardenModels` 烘焙网格和程序化配方。

`Tools/Invoke-XrViewSmoke.ps1` 在隔离副本中生成双色 UV 与多材质样例，检查实际画面、预览颜色、碰撞隔离和缺失几何回退。目录模型审计同时检查透窗射线和三角形预算。

当前共享资产目录版本为 `asset-library-4`，包含 23 个园林构件和一个通用货箱样例。参考庭院从早期 26 件增加到 42 件，遮挡任务样例使用 43 件，新增松、梅、荷花、太湖石、石灯笼、青釉花瓶和圆石桌茶具，增强漏窗菱花、石铺和水岸，并以 Unity 近景渲染审计主要模型。新建或迁移的工作空间两端使用相同资产目录和 M6 联机协议。

新增几何由项目 C# 源码生成并由正式 Windows、Android 构建预先烘焙。24 个园林及通用资产的单体最坏三角形预算低于每件 3,334 个，`Invoke-XrViewSmoke.ps1` 保持每张证据 PNG 上限为 1,048,576 字节。当前桌面 Unity 合成回归不能代替 PICO 头显内的漫游舒适度和设备性能验证。

仓库还包含 `Project/Assets/Resources/GardenPrefabs/builtin_yard_bench.prefab` 的贴图接入样例。它使用 `Project/Assets/Art/GardenBench/` 中两张 CC0 diffuse 贴图，每张文件小于 1 MiB，正式交互仍由目录碰撞代理负责。

## 版本边界

**当前 Project 已在 v11 构建后更新，Releases/v11-NONFINAL 中 APK/Windows 包属于较早冻结源码。** 请从当前源码重新构建并重新记录输入及产物散列。首个 Git 提交保留了冻结 v11 的 Unity 输入，当前提交保留最新工作区源文件。

项目负责人已验证局域网实时同步改动成功。v11 冻结记录里的真机交互、漫游、碰撞、WIM、舒适性、性能、离线使用和 Windows 人工操作仍有待验项。详见 [协作交接](Documents/v11-acceptance-handoff.md) 和 [候选说明](Releases/v11-NONFINAL/README.md)。

## 协作约定

保留 Unity .meta 文件。个人签名密钥、许可证凭据、设备标识、用户数据、原始运行日志和 Unity Library 不进入公开提交。公开证据与文档已遮蔽设备序列号及个人用户目录，历史记录中的旧散列仅指原始本地文件。
