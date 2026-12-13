# 汇总非最终候选

`Publish-NonfinalGardenCandidate.ps1` 只核验现有产物和证据，不启动 Unity、Player、ADB 或模拟器，不写入历史检查点。所有输入和输出均在 `D:\VR_PICO`。使用 PowerShell 7；以下占位符必须替换为本轮实际文件名。

```powershell
Set-Location -LiteralPath 'D:\VR_PICO'
& .\Tools\Publish-NonfinalGardenCandidate.ps1 `
  -WindowsCheckpointDirectory 'D:\VR_PICO\Releases\Checkpoints\Windows-NONFINAL-<run>' `
  -SourceCheckpointDirectory 'D:\VR_PICO\Releases\Checkpoints\Source-NONFINAL-<run>' `
  -WindowsBuildReportPath 'D:\VR_PICO\Documents\TestEvidence\WindowsCleanSettingsExcluded-<run>.json' `
  -AndroidBuildReportPath 'D:\VR_PICO\Documents\TestEvidence\PicoGardenRoomBuild-<run>.json' `
  -XrSyntheticReportPath 'D:\VR_PICO\Documents\TestEvidence\XrViewSmoke\<xr-run>.json' `
  -CoreLogicReportPath 'D:\VR_PICO\Documents\TestEvidence\M2-OfflineCoreTests.json' `
  -GardenAuditReportPath 'D:\VR_PICO\Documents\TestEvidence\XrViewSmoke\<xr-run>-Garden.json' `
  -EmulatorPreflightReportPath 'D:\VR_PICO\Documents\TestEvidence\PicoGardenRoomEmulator\Run-20261210T025807573Z.json' `
  -EmulatorPreflightNotesPath 'D:\VR_PICO\Documents\TestEvidence\PicoGardenRoomColdStart-20261210.md'
```

- Windows 和 Android 均以同一轮导出脚本的 `Extracted\Project` 为输入。两份逐文件输入清单必须和源码 ZIP 的 `Assets`、`Packages`、`ProjectSettings` 清单完全一致。
- Windows 打包运行证据绑定实际发布 Player GUID。独立的 XR 合成报告和园林报告绑定另一个同场景测试 Player GUID，并核对其输入等于归档源码；不会把两个 GUID 或两组运行证据混用。
- 指定 v5 模拟器预检属于历史构建，预检在 APK 安装前失败，无应用运行证据。不用它来替代候选 APK 的测试。没有物理 PICO 4，最终验收矩阵原样保留。
- 三份产物必须含字节一致的 Noto/OFL 通知，并放入 `Artifacts/`。通过后输出新 `Releases\Checkpoints\Garden-NONFINAL-<timestamp>`；仅在校验完成后发布，失败中间文件若有则留在 `.agent_tmp\garden-candidate-publish`。
