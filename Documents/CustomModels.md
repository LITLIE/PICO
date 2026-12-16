# 从自制模型到双端共同编辑

两端使用同一阶段的 Windows 和 PICO 应用。PC 可追加静态模型，PICO 通过房间接收资源。G4 附带本地 v12 工作区的三个景石包、远塔、长椅与凉亭，文件名和大小见[基线记录](TestEvidence/Editor-v12-baseline.json)。这些包的来源记录为本地转换产物，具体原始建模文件的作者和再分发许可待提供者确认。

## 第一次导入

1. 在 `Import-Models.cmd` 旁建 `Imports` 文件夹。每个作品用一个子文件夹，例如 `Imports/茶桌/茶桌.glb`。优先使用已嵌入贴图的 GLB。FBX、OBJ 或文本 glTF 的配套文件要一起放入，保留相对目录，例如 `Imports/茶桌/茶桌.obj`、`茶桌.mtl` 和 `wood.jpg`。
2. PC 需要 Node.js 18 或更高版本。双击 `Import-Models.cmd` 会递归转换 `Imports` 中的所有支持文件。也可直接把模型文件拖到该脚本图标上。完整的 G4 包附带转换器和许可证，可离线转换。终端逐件显示三角形数、米制尺寸、输出路径或失败原因。
3. 打开 PC 编辑器，「作品」页可核对「模型包目录与导入状态」。切到「模型库」点「刷新」和「自制」，点选模型行，将轮廓移到场景中，单击确认。预览时可用 `Q/E` 旋转、`+/-` 缩放、`Esc` 取消。已放置的模型可像其他物件一样选择、移动、复制、撤销和保存。
4. PC 点「联机」中的「主持」，PICO 在同一局域网内加入。庭院同步整库，开放世界先同步作品引用的模型及工坊外观。PICO 在第五页「模型库」点「自制」请求其余模型，滚动后点选可见行，松开扳机后再确认放置。联机中追加导入后在 PC 上再次点「刷新」，待模型同步完成再使用。

## 调整名称和尺寸

在项目根目录或新版 Windows 解压目录打开 PowerShell。下例把茶桌最长边设为 1.8 米，显示名设为“石桌”。

```powershell
node .\Tools\Import-Model.cjs ".\Imports\茶桌\茶桌.fbx" --size 1.8 --name "石桌"
```

默认名称来自文件名，最长边为 1 米，允许 0.05 至 10 米。工具将节点变换烘焙进网格，按比例缩放、水平居中、底部落地。建议导出时以 Y 轴向上，并检查模型正面、比例和贴图朝向。选择 `--out .\UserData\Models` 可以指定工具所在根目录下的输出文件夹。

## 找到模型和作品

| 使用环境 | 默认模型包目录 | 默认作品目录 |
| --- | --- | --- |
| 当前 Unity 开发工程 | `D:\VR_PICO\UserData\Models` | `D:\VR_PICO\UserData\Works` |
| 新版 Windows | EXE 旁的 `UserData/Models` | EXE 旁的 `UserData/Works` |
| PICO | `Application.persistentDataPath/Models` | `Application.persistentDataPath/Works` |

工具默认输出到脚本旁的 `UserData/Models`。若从其他源码副本转换，或启动时设置了 `-WorkRoot`，请将生成的 `.pmodel` 复制到 PC 界面所示的目录。`Models` 与 `Works` 同级。换机或备份时一起复制这两个目录，原始建模文件另存于 `Imports`。

每个 `.pmodel` 以包内容的 SHA-256 命名。相同输入、名称和尺寸生成相同包时会复用已有文件。名称或几何发生变化会生成新 ID，旧作品继续引用旧包。刷新只增加物件。整理模型库时，先备份并退出应用，再把暂时不用的包移出 `Models`。缺包的作品无法完整加载，恢复原文件名后刷新并重试。

## 格式和资源预算

- 可读入 GLB、glTF 2.0、FBX、OBJ、DAE、STL、PLY、3DS 的静态网格。GLB 需内嵌数据，文本 glTF 支持模型目录内相对引用的 `.bin`、PNG 和 JPEG。建议导出前将面三角化，移除点、线、动画、骨骼、形变和必需压缩扩展。
- 显示使用不透明基础色、第一组 UV 和 PNG/JPEG 基础色贴图，Unity 重新计算法线。将复杂节点材质、顶点色或程序纹理先烘焙到基础色贴图。透明、镂空、法线贴图、金属度和自定义着色器的效果需要另行制作。
- 预算于 2026-12-14 提高，用于接纳 4,096 见方的导出贴图：转换器仍只保留基础色一张，法线与金属通道被忽略。单张 4,096 见方贴图解码后约 64 MiB RGBA，因此转换器会对超过 12,582,912 像素的模型打印内存提示。多件高分辨率模型同时载入会显著占用头显内存，需在真机上确认。
- 每个主文件最多 96 MiB，读取外部配套文件时合计最多 192 MiB。单包最多 96 MiB、90,000 个顶点、30,000 个三角形、8 种材质。贴图单边最多 4,096 像素，单包合计最多 50,331,648 像素。
- 每端已加载库上限为 32 件、640 MiB、400,000 个三角形、302,000,000 个贴图像素，先达到任一上限就需精简。加入端已有缓存也占预算。12 米院落的 60 个可编辑实例上限独立计算。
- 拾取、通行与遮挡按包围盒判断。门洞、可走桥面或带专用承托面的构件适合在 Unity 中配置独立的碰撞和任务规则。替换内置资产时，把美术文件放在 `Project/Assets/Art/`，按资产 ID 制作 `Resources/GardenPrefabs/` 下的 Prefab，再更新两端构建。

## 转换与同步实现

`Tools/Import-Model.cjs` 在 PC 本机使用 assimpjs 0.0.10 和 WebAssembly 解析原文件。转换器会校验 `.agent_cache/assimpjs-0.0.10/` 中的四个文件，包含 Assimp 与 assimpjs 的许可证。遇到缺失或散列错误的文件时从 jsDelivr 补取并验证。转换时原始模型留在本机。作者、来源、授权和改动可记录在 `Documents/GardenModelSources.csv` 和 `Documents/ThirdPartyAssets.csv`。[assimpjs 项目](https://github.com/kovacsv/assimpjs) · [Unity 模型格式文档](https://docs.unity3d.com/2022.3/Documentation/Manual/3D-formats.html)

两端使用 `StaticModel.cs` 解码 PSM1 包。`RoomModelSync.cs` 按 96 KiB 分块传输，校验会话、偏移量及 SHA-256。`RuntimeModels.cs` 在完整校验和载入后通过临时文件提交到本地。重连时会复用已验证的完整包，未收完的包从头传输。`Validation/StaticModelTests.cs` 覆盖目录注册、存档校验、多块传输、缓存命中、乱序、损坏和跨房间数据。
