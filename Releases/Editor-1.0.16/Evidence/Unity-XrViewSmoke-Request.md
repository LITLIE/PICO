# Unity XR 菜单回归外写授权申请

日期：2026-12-15（Asia/Hong_Kong）

状态：前一对话已针对本申请回复“全部授权”。截至第一阶段 Windows 桌面预览，已在此范围内执行合成回归，最新报告为 `TestEvidence/XrViewSmoke/20261215T042413820Z.json`。

## 请求的操作

运行下面的工作区脚本：

```powershell
& 'D:\VR_PICO\Tools\Invoke-XrViewSmoke.ps1'
```

脚本会从 `D:\VR_PICO\Project` 复制干净的 Unity 工程到 `D:\VR_PICO\.agent_tmp\xr-view-smoke\<runId>\Project`，去掉 PICO 专用插件后使用已安装的 Unity 2022.3.34f1c1 构建 Windows Mono 回归 Player。运行 Player 前，会把 `UserData\Models` 中的六个 v12 `.pmodel` 包暂存到该 Player 的 `UserData\Models`，校验包名 SHA-256、大小和 v12 基线，然后在隐藏窗口中运行 150 秒以内的合成 XR 菜单、射线、文本渲染及庭园回归。这样模型库检查会使用实际六个自制资产。它不会启动 Unity Hub、安装依赖、启动 ADB、安装 APK、连接头显或更改防火墙。

工作区输出位于 `D:\VR_PICO\Builds\Windows\XrViewSmoke\<runId>`、`Logs\XrViewSmoke` 和 `Documents\TestEvidence\XrViewSmoke`。源码副本的 Unity Library 与临时文件在 `.agent_tmp`。按新加的路径守卫，只有确认 Unity、Player 及命令行仍引用该副本的工作进程全部停止后，才删除本次确切的 `.agent_tmp\xr-view-smoke\<runId>`。Player、报告、日志、截图与 Unity 缓存保留在工作区。

## 可能触及的工作区外目的地

下列文件在先前 Unity 运行中发生过更新，或属于 Unity Licensing Client 会维护的确定状态文件。当前大小只来自只读元数据盘点，未读取文件内容。

| 精确路径 | 当前大小 | 估计变化 |
|---|---:|---|
| `C:\Users\wzc\AppData\Local\Unity\Editor\upm.log` | 1,694 B | 增补数 KiB |
| `C:\Users\wzc\AppData\Local\Unity\Unity.Licensing.Client.log` | 6,886,476 B | 可能追加日志 |
| `C:\Users\wzc\AppData\Local\Unity\Unity.Entitlements.Audit.log` | 4,817,110 B | 可能追加许可审计记录 |
| `C:\Users\wzc\AppData\Local\Unity\config\production.json` | 2,301 B | 少量服务状态更新 |
| `C:\Users\wzc\AppData\Local\Unity\config\user-services-config.json` | 36 B | 少量服务状态更新 |
| `C:\Users\wzc\AppData\Local\Unity\licenses\packages\packageAccessControlList.etag` | 34 B | 许可包清单状态更新 |
| `C:\Users\wzc\AppData\Local\Unity\licenses\packages\packageAccessControlList.xml` | 4,376 B | 许可包清单状态更新 |
| `C:\ProgramData\Unity\Unity_lic.ulf` | 2,698 B | 已有许可状态更新 |
| `C:\Users\wzc\AppData\LocalLow\Unity\CoreBusinessMetrics.db` | 671,744 B | SQLite checkpoint 可能更新主库 |
| `C:\Users\wzc\AppData\LocalLow\Unity\CoreBusinessMetrics.db-wal` | 4,754,512 B | SQLite 遥测事务可能追加 |
| `C:\Users\wzc\AppData\LocalLow\Unity\CoreBusinessMetrics.db-shm` | 32,768 B | SQLite 共享内存状态可能更新 |
| `C:\Users\wzc\AppData\LocalLow\Unity\Editor\719672514\config` | 292 B | Editor 状态更新 |
| `C:\Users\wzc\AppData\LocalLow\Unity\Editor\719672514\values` | 413 B | Editor 状态更新 |
| `C:\Users\wzc\AppData\LocalLow\DefaultCompany\Jiangnan M2 Room Graybox\Player.log` | 14,234 B | Player 显式重定向日志后通常不变，列入可能的运行时维护范围 |
| `C:\Users\wzc\AppData\LocalLow\DefaultCompany\Jiangnan M2 Room Graybox\Player-prev.log` | 13,995 B | Player 显式重定向日志后通常不变，列入可能的运行时维护范围 |

Unity Editor 还可能维护下列两个精确注册表键。只请求 Unity 自身在这两个键下更新偏好，不请求代理或项目代码写入注册表：

- `HKEY_CURRENT_USER\Software\Unity Technologies\Unity Editor 5.x`，现有 Unity Editor 偏好键。
- `HKEY_CURRENT_USER\Software\DefaultCompany\Jiangnan M2 Room Graybox`，当前 Unity Player 产品键。

Windows Player 使用 D3D11 显示和渲染菜单预览时，图形驱动可能更新以下着色器缓存目录。这些不是 Unity 缓存，因此单独列入请求：

| 精确路径 | 只读盘点 | 估计变化 |
|---|---:|---|
| `C:\Users\wzc\AppData\Local\D3DSCache` | 814 个条目，约 18.6 MiB | 可能新增或更新驱动缓存 |
| `C:\Users\wzc\AppData\Local\NVIDIA\GLCache` | 44 个条目，约 56.9 MiB | 可能新增或更新驱动缓存 |
| `C:\Users\wzc\AppData\Local\NVIDIA\DXCache` | 盘点时不存在 | 驱动需要时可能创建 |

Unity 缓存写入按用户本轮说明豁免。所有受控的 UPM、Bee、Gradle、TEMP/TMP 缓存都指向工作区。C 盘 Unity 缓存不在申请范围内。

## 估算与清理

增量构建预计 10–30 分钟。脚本的 Unity 超时为 90 分钟，Player 超时为 150 秒。工作区副本、Unity Library、构建物和截图预计占用约 0.5–3 GiB。六个 v12 模型包当前合计 127.02 MiB，复制后随 Windows Player 保留，Player 目录连同模型预计约 220–300 MiB。工作区内本次源码副本会在进程停止并核实路径后删除。

工作区外日志、许可状态、数据库、Player 日志、图形驱动缓存及注册表键均不自动删除、截断、还原或清理。Unity 与许可日志更新预估为 0–20 MiB，图形驱动缓存预计新增 0–100 MiB，合计预计 0–120 MiB，没有由 Unity 或驱动保证的硬上限。如果用户只批准上表具体路径和键，其他路径不在授权内。

请明确回复是否批准运行上述脚本，并授权 Unity 在上表列出的确切文件、图形缓存目录与两个确切注册表键内写入。未获批准前不会运行。
