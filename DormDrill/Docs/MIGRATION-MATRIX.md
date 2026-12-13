# 底座剥离矩阵

从 V1《咫尺江南》到 DormDrill 的文件级处置清单

- 基准：`D:\VR_PICO\Project\Assets\_Project`（Unity 2022.3.34f1c1，29 个 C# 文件）
- 日期：2026-12-11
- 处置代号：`KEEP` 原样复用 · `ADAPT` 改造复用 · `REWRITE` 重写 · `DROP` 删除

---

## 1. 汇总

| 处置 | 数量 | 体量占比（按源码字符） | 说明 |
|---|---|---|---|
| KEEP | 11 | 约 30% | 与题材无关的基础设施，零改动 |
| ADAPT | 13 | 约 35% | 结构保留、内容替换 |
| REWRITE | 1 | 约 5% | 资产表现层整体替换 |
| DROP | 4 | 约 30% | 园林题材专有 |

> 体量为粗估：`PicoGardenRoomView.cs`（115KB）与 `RoomGrayboxView.cs`（74KB）两文件即占全量源码一半以上，二者均为 ADAPT，故"改造"一项实际工作量最重。

## 2. 逐文件处置

### 2.1 Editor

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `Editor/BuildAutomation.cs` | ADAPT | 改包名 `com.dormdrill.emergency`、改启动 Scene、改产物命名；**保留**双端构建流水线、20 项构建前门禁、`PXR_BuildProcessor` 注册校验、`BuildReport.totalErrors` 拒绝逻辑 |

### 2.2 Domain

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `Domain/SpaceAuthority.cs` | KEEP | 权威状态机、revision、能力校验均与题材无关。仅在使用方调整消息类型 |
| `Domain/EditCommand.cs` | KEEP | 通用编辑命令 |
| `Domain/SpaceDocument.cs` | ADAPT | 序列化结构增加 `scenarioId`、`seed`、`layoutId` 字段；保留版本号与校验逻辑 |
| `Domain/AssetCatalog.cs` | ADAPT | 目录内容由"园林构件"换成"宿舍道具/设施/构件"；`asset-library-3` 改 `dorm-library-1` |
| `Domain/VisitorSafety.cs` | ADAPT | 保留"站立/可达/净空"判定骨架，语义改为逃生通道净空与可达性检查 |
| `Domain/GrayboxAssetSet.cs` | ADAPT | 灰盒几何体集合替换为宿舍模块（房间壳、门、楼梯段、走廊段、家具块） |
| `Domain/EditorAssetLibrary.cs` | DROP | 园林 16 项配方注册，无对应物 |
| `Domain/JiangnanCourtyardTemplate.cs` | DROP | 江南小院模板 |
| `Domain/GardenSpaceMapper.cs` | DROP | 1:15 沙盘 ↔ 1:1 坐标映射，DormDrill 只有 1:1 |
| `Domain/ThroughWindowChallenge.cs` | DROP | 透窗借塔任务与几何遮挡评估 |

### 2.3 Networking

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `Networking/FramedTcpHost.cs` | KEEP | 主机端监听与连接管理 |
| `Networking/FramedTcpPeer.cs` | KEEP | 对端连接与重连 |
| `Networking/MessageFrameCodec.cs` | KEEP | 帧编解码 |
| `Networking/RoomUndoLedger.cs` | KEEP | 撤销账本；演练中的"布置修改"仍可用 |
| `Networking/RoomProtocolCoordinator.cs` | ADAPT | 改握手名（`m5-editor-3` → `dorm-drill-1`）、目录 ID；新增场景与灾情消息的路由分支；保留协议/应用/目录/模板/会话不匹配的拒绝逻辑 |
| `Networking/RoomWireMessage.cs` | ADAPT | 追加消息类型：`ScenarioAssign`、`DrillStart`、`DrillEvent`、`DrillReport` |
| `Networking/RoomPlayerSmokeTest.cs` | KEEP | 双端 20+20 提交、断线冻结、重连快照回归脚手架，直接可用 |
| `Networking/GrayboxRoomAdapter.cs` | ADAPT | 适配新的房间图模型；移除沙盘缩放相关路径 |
| `Networking/RoomGrayboxView.cs` | ADAPT | 保留"编辑器视图 + 列表 + 选择"骨架；删除 1:15 微缩、抬升、复位、园林模板菜单；新增灾情参数面板 |
| `Networking/RegisteredAssetPresentation.cs` | REWRITE | 原为 17 个烘焙顶点色网格配方，全部作废；改为宿舍资产表现层（含 LOD 与合批策略） |

### 2.4 Persistence

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `Persistence/WorkStore.cs` | ADAPT | 作品槽结构增加演练记录区；保留备份与损坏恢复逻辑 |
| `Persistence/UnityWorkStore.cs` | KEEP | Unity 侧读写实现 |

### 2.5 XR

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `XR/XrHeadPoseDriver.cs` | KEEP | 头部姿态驱动 |
| `XR/Pico4ControllerProfileFeature.cs` | KEEP | PICO 4 控制器 Profile |
| `XR/XrRuntimeProbe.cs` | KEEP | **诊断价值极高**，XR 初始化排障直接复用 |
| `XR/PicoGardenRoomView.cs` | ADAPT | 115KB 主视图。拆为两部分：① `XrShell`（XR rig、瞬移、分段转向、世界空间菜单、IPv4/端口键盘）原样保留；② 园林专有交互（沙盘选择、WIM 任务 UI、模板确认页）删除，替换为演练 HUD 与灾情面板 |

### 2.6 Runtime 根

| 文件 | 处置 | 具体动作 |
|---|---|---|
| `Runtime/GrayboxBootstrap.cs` | ADAPT | 场景引导改为加载宿舍布局 |
| `Runtime/GrayboxSmokeTest.cs` | ADAPT | 冒烟测试骨架保留，用例换成宿舍场景 |

## 3. 新建清单（目标结构）

```
DormDrill/Project/Assets/_DormDrill/
├─ Base/            ← 从 V1 拷入的 KEEP 文件（不改命名空间）
├─ Domain/          RoomGraph · DormLayout · DeterministicRng
│                   ScenarioDefinition · ScenarioStateMachine · HazardEvent · EvacuationRouter
├─ Simulation/      FireSpreadModel · SmokeField · QuakeMotionModel · DebrisField    （二期 WindField）
├─ Interaction/     Extinguisher · WetTowel · DoorBlock · AlarmPanel · ExitSign · StairChoice
├─ Evaluation/      Rubric · DrillRecord · ReportWriter
├─ Networking/      DrillEventSync
├─ XR/              XrShell · DrillHud · ComfortDecoupler
├─ Editor/          DormBuildAutomation · LayoutAuthoringTool
├─ Content/         DormLayouts/*.json · Scenarios/*.json
└─ Scenes/          Bootstrap · Dorm_Floor1
```

## 4. 剥离执行顺序（M0 三天）

| 步骤 | 动作 | 验收 |
|---|---|---|
| 1 | 新建 Unity 工程，`manifest.json` 逐字复制 V1（含 PICO SDK 提交锁），`ProjectVersion.txt` 固定 `2022.3.34f1c1` | 工程能打开，无包解析错误 |
| 2 | 拷入 11 个 KEEP 文件 + 13 个 ADAPT 文件的原始副本 | 编译零错误，允许暂时无引用的警告 |
| 3 | 删除或注释 DROP 文件及其引用点 | 编译零错误 |
| 4 | 新建空 Scene，挂 `XrShell` 与探针，配置 PXR 设置注册 | Windows Player 能启动 |
| 5 | Android ARM64 构建 → 安装到 PICO 4 | 双眼画面 + 控制器指向可见 |
| 6 | 复跑 V1 的离线回归脚本（指向新目录） | 记录通过数与诊断数，作为新基线 |

**第 5 步是硬门槛**：V1 至今未通过这一项（`KnownIssues.md`：XR 子系统计数 0、stereo=false）。DormDrill 若在此处卡住，说明是环境而非题材问题，应停止派生并回到共因故障处理。

## 5. 禁止事项

1. 不把 V1 工程整目录复制为 DormDrill——会带入 17 个园林网格、场景、光照与目录配置，清理成本高于重建
2. 不在 DormDrill 中引用 `D:\VR_PICO\Project` 的任何路径（会形成隐式耦合）
3. 不修改 V1 的 `Releases/`、`TestEvidence/`、`Documents/` 下已冻结的校验记录
4. 不升级 Unity 版本或 PICO SDK 提交，除非 V1 的兼容性问题先被解决并有结论
