# PICO 模拟器回环点击确认

仅 `Invoke-PicoEmulatorApkSmoke.ps1` 的 `-GardenRoomLoopbackPort` 点击计划需要逐步确认。`-GardenRoomTapApprovalSeconds` 默认每步 60 秒，可设 1–120 秒；`-GardenRoomObserveSeconds 110` 仍在整份计划派发完成后单独计时。

1. 从脚本输出打开本步 `before` PNG，确认当前页、操作目标及坐标。下一步也要检查上一步的预期页面或房间状态。菜单隐藏、状态不明或目标不符时，不提交确认；不要在等待期间操作 Guest。
2. 确认后在另一个 PowerShell 中，将**本步打印的准确路径和大写 SHA-256** 代入。先写同目录临时文件，再改名发布，避免脚本读到半写入内容：

   ```powershell
   $approvalPath = '<本步打印的 D:\VR_PICO\.agent_tmp\...\Approve-....sha256 路径>'
   $approvedSha256 = '<本步打印的 SHA-256>'
   Set-Content -LiteralPath ($approvalPath + '.pending') -Value $approvedSha256 -Encoding ascii -NoNewline
   Move-Item -LiteralPath ($approvalPath + '.pending') -Destination $approvalPath
   ```

3. 每步只接受本次运行的独立确认文件，不要预填或复用。超时、散列不匹配、前景进程或视口改变时，本步和后续动作停止。确认和 Host `completed` 都不能证明 Guest 命中、加入或双向同步。
