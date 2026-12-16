# Noto Sans CJK SC Regular — 字体来源与许可

- 上游：官方 [notofonts/noto-cjk](https://github.com/notofonts/noto-cjk)，[Sans2.004 标签](https://github.com/notofonts/noto-cjk/releases/tag/Sans2.004)指向不可变提交 `523d033d6cb47f4a80c58a35753646f5c3608a78`。于 2026-12-10 取得。
- 字体：[`Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf`](https://raw.githubusercontent.com/notofonts/noto-cjk/523d033d6cb47f4a80c58a35753646f5c3608a78/Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf)。未修改、未子集化、未重命名字体。输入具有 `OTTO` 标识和 `CFF ` 表，没有 `fvar` 表，是静态 OpenType CFF，非可变字体。OpenType `name` 表记录 family `Noto Sans CJK SC`、subfamily `Regular`、版本 `2.004`。
- 精确版权文字（OpenType `name` ID 0，英文 1033）：`© 2014-2021 Adobe (http://www.adobe.com/).`。`name` ID 13 确认许可为 SIL Open Font License 1.1。
- 许可原文：该提交根目录的官方 [`LICENSE`](https://raw.githubusercontent.com/notofonts/noto-cjk/523d033d6cb47f4a80c58a35753646f5c3608a78/LICENSE)，字节原样保存在 `NotoSansCJKsc-OFL-1.1.txt`。`NotoSansCJKsc-NOTICE.txt` 将上述版权与同一原文合成便于随包提供的可读文件。

| 文件 | 字节数 | SHA-256 | Git blob SHA-1 |
|---|---:|---|---|
| `Project/Assets/Resources/NotoSansCJKsc-Regular.otf` | 16437364 | `2C76254F6FC379FDDFCE0A7E84FB5385BB135D3E399294F6EEB6680D0365B74B` | `dc15562470b4f842321894787a0d066879ccff8b` |
| `NotoSansCJKsc-OFL-1.1.txt` | 4301 | `6A73F9541C2DE74158C0E7CF6B0A58EF774F5A780BF191F2D7EC9CC53EFE2BF2` | `d952d62c065f3f35fb83a173496e90b21525aef3` |
| `NotoSansCJKsc-NOTICE.txt` | 4552 | `68D63A0DDC457D984716F6906D58F4888DAC036B094D1AE6E4CA7AD82F582C3D` | 项目组合版权与官方许可 |

首次完整 HTTPS 读取在 150 秒超时，未写入成品。随后使用独立 HTTP Range 请求验证 16 个连续范围、拼接总长度，并按上游提交树公布的 Git blob 散列核对字体和许可。项目 `.meta` 仅声明 Unity 动态字形与随 Player 包含字体数据，不改上游字体文件。运行时 `Resources.Load<Font>("NotoSansCJKsc-Regular")`；字体字节和元数据已验证，Unity 导入、设备中文显示与字形性能需另行实测。

## 再分发

- OFL 1.1 允许使用、嵌入、随其他软件捆绑、再分发未修改字体；不得单独出售字体。字体本身始终保留 OFL 1.1，不改变应用其余代码或资源的许可证。
- 每份带有字体的 Windows ZIP、APK 和源码 ZIP 都应包含版权与完整 OFL。项目在 `Project/Assets/StreamingAssets/ThirdParty/NotoSansCJKsc-NOTICE.txt` 存放与本目录逐字节一致的副本。Windows Player 应在 `<程序名>_Data/StreamingAssets/ThirdParty/` 放置可直接打开的原文；APK 的 ZIP 条目应为 `assets/ThirdParty/NotoSansCJKsc-NOTICE.txt`。Android 应用内可经 `UnityWebRequest` 从 `Application.streamingAssetsPath` 对应的 APK URL 读取，不可用普通文件 API 读取该 URL。应在发布验证时核对两端实际包内路径和字节，并在安装/使用指南注明查阅方式。分发 APK 旁可同时附上同一 notice，不能以旁附文件替代 APK 内的 notice。
- 当前字体未修改。未来若做子集或改字体，必须重新核查 OFL 的衍生字体、保留名称与不得暗示原版权方背书等义务。
