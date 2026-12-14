# 从自制模型到双端共同编辑

使用包含模型同步功能的同一版 Windows 和 PICO 应用。仓库内的 v11 候选早于这项功能，需要先从当前源码重建并更新两端。此后可以在 PC 上追加静态模型，PICO 通过房间接收资源。

## 第一次导入

1. 在 `Import-Models.cmd` 旁建 `Imports` 文件夹。每个作品用一个子文件夹，例如 `Imports/茶桌/茶桌.glb`。优先使用已嵌入贴图的 GLB。FBX、OBJ 或文本 glTF 的配套文件要一起放入，保留相对目录，例如 `Imports/茶桌/茶桌.obj`、`茶桌.mtl` 和 `wood.jpg`。
2. PC 需要 Node.js 18 或更高版本。双击 `Import-Models.cmd` 会递归转换 `Imports` 中的所有支持文件。也可直接把模型文件拖到该脚本图标上。首次运行会联网下载并校验固定版本的工具和许可证，后续可以离线转换。终端逐件显示三角形数、米制尺寸、输出路径或失败原因。
3. 打开 PC 编辑器，核对“模型包目录”。点“刷新模型库”，在列表顶部找到新物件，点“预览放置”，将轮廓移到场景中，单击确认。预览时可用 `Q/E` 旋转、`+/-` 缩放、`Esc` 取消。已放置的模型可像其他物件一样选择、移动、复制、撤销和保存。
4. PC 点“主持”，PICO 在同一局域网内加入。主机会共享**整个已加载的自制模型库，包括尚未放入场景的物件**。加入端校验并缓存缺失的模型，再接收最新场景。PICO 在编辑页用上一个或下一个物件选择并放置。联机中再次导入，PC 重新点“刷新模型库”即可补传，传完后新物件可供双方选择。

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
- 每个主文件最多 20 MiB，读取外部配套文件时合计最多 64 MiB。单包最多 8 MiB、90,000 个顶点、30,000 个三角形、8 种材质。贴图单边最多 2,048 像素，单包合计最多 4,194,304 像素。
- 每端已加载库上限为 32 件、32 MiB、180,000 个三角形、16,777,216 个贴图像素，先达到任一上限就需精简。加入端已有缓存也占预算。12 米院落的 60 个可编辑实例上限独立计算。
- 拾取、通行与遮挡按包围盒判断。门洞、可走桥面或带专用承托面的构件适合在 Unity 中配置独立的碰撞和任务规则。替换内置资产时，把美术文件放在 `Project/Assets/Art/`，按资产 ID 制作 `Resources/GardenPrefabs/` 下的 Prefab，再更新两端构建。

## 转换与同步实现

`Tools/Import-Model.cjs` 在 PC 本机使用 assimpjs 0.0.10 和 WebAssembly 解析原文件。首次从 jsDelivr 取回四个固定散列的文件，存入 `.agent_cache/assimpjs-0.0.10/`，包含 Assimp 与 assimpjs 的许可证。转换时原始模型留在本机。作者、来源、授权和改动可记录在 `Documents/GardenModelSources.csv` 和 `Documents/ThirdPartyAssets.csv`。[assimpjs 项目](https://github.com/kovacsv/assimpjs) · [Unity 模型格式文档](https://docs.unity3d.com/2022.3/Documentation/Manual/3D-formats.html)

两端使用 `StaticModel.cs` 解码 PSM1 包。`RoomModelSync.cs` 按 96 KiB 分块传输，校验会话、偏移量及 SHA-256。`RuntimeModels.cs` 在完整校验和载入后通过临时文件提交到本地。重连时会复用已验证的完整包，未收完的包从头传输。`Validation/StaticModelTests.cs` 覆盖目录注册、存档校验、多块传输、缓存命中、乱序、损坏和跨房间数据。
