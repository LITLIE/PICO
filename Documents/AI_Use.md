# AI 使用与模型来源

用户于 2026-12-10 说明暂没有已完成的手工模型，授权由 AI 协助完成建模并会如实披露。本文记录实际制作方式，**不声称模型为学生亲自手工制作，也不替代课程方对“主要模型原创”的判断**。

- 项目中的园林外观由本工程的 C# 规则与 Unity Mesh API 生成。AI 协助设计模块造型、编写和调整几何、着色器、贴合尺寸、编辑功能与测试；弧拱洞与洞壁是网格，亭/塔的曲面瓦檐与檐角、石块分面、竹叶、塘岸和地面纹理由可审阅的源文件定义。没有把下载的园林模型冒充自制，也没有使用图像生成器或独立 3D 生成服务输出模型文件。
- 造型为本项目编写、使用 AI 的程序化建模，不是历史园林的精确测绘或复制。旧检查点使用 Unity 方块占位；旧包不包含这里说明的新园林模型。
- 主要生成器在 `Project/Assets/_Project/Runtime/Networking/RegisteredAssetPresentation.cs`；颜色/光照在 `Project/Assets/Resources/GardenSurface.shader`；米制规格、放置规则与任务模板在 `Project/Assets/_Project/Runtime/Domain/`。Unity 构建前烘焙可复用网格。对应目录和建模记录见 `GardenModelSources.csv`。
- 本轮没有引入第三方园林模型或材质包。新增的带贴图园凳示例使用 Poly Haven 的两张 CC0 diffuse 贴图，来源、作者、URL、日期、大小和哈希记录在 `ThirdPartyAssets.csv`。未修改的 Noto Sans CJK SC Regular 2.004 仅用于中文界面，按 SIL OFL 1.1 捆绑版权和完整许可，见 `ThirdPartyAssets.csv`、`References/AssetLicenses/` 及软件内置 `StreamingAssets/ThirdParty/`。
- 课程材料建议原样披露：“我使用 AI 协助设计并生成了本项目的程序化园林模型、部分代码和说明。提交的网格可用附带 Unity 源码重新生成，没有使用现成的园林模型包；本人未把这些网格作为自己独立手工建模的成果申报。”如课程另有“主要模型须本人手工制作”规则，需按课程要求处理。

- 2026-12-13续作：门券双面细化、亭斜撑、石/柱轮廓、竹叶变化、池岸及16格铺地与六类米制表面均由AI辅助C#/Shader生成。三站游园引导的几何结果只解释遮挡，不构成文化权威审美评价。
- 2026-12-14续作：新增青松、梅花、带镂空的太湖石、四面石灯笼、荷花组、青釉花瓶、圆石桌茶具，并把漏窗格屏改成菱花纹。参考庭院由26件增加到42件，目录包含23件园林模型。全部网格与材质逻辑由本地可读 Unity C# Mesh API 和着色器产生，没有下载园林模型或引入新的第三方模型。
- 2026-12-14，AI 辅助编写了 PC 端静态模型转换器、Unity 网格与贴图加载器、模型同步协议及回归检查。转换工具通过 assimpjs 0.0.10 解析文件，首次运行时获取并校验 Assimp 与 assimpjs 的许可文本。导入者应独立记录作品作者、许可和改动。详见[工具来源](https://github.com/kovacsv/assimpjs)和[导入指引](CustomModels.md)。
