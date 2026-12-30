# FM27Assistant 开发与排错日志

## 已知坑与约束
- `game_plugin.dll` 带 Denuvo 反篡改（`.impdata`/`.xcode`），所有功能必须走官方 `SI.Bindable.Bindings` / `GameInteropSubsystem` / 官方 IGE 通道，禁止硬编码原生内存偏移。
- 官方 IGE 的 `EditorFieldReference` 由 C++ 懒加载，不能直接跳写叶子路径（会读出 `MaxValue=0`）；必须先 `OpenPinned` 父节（如 `PlayerAttributeSections`）并沿主干逐级查询子项后再写 `PropertyValue`。
- 球员 IGE 当前能力（CA）叶子固定位于 `0:1,1:0,2:0,3:1,4:0`（门将与外场通用），且 `PersonReference` 可免开 IGE 直接只读 `PlayerCurrentAbility`、`PlayerPotentialAbility`、`IsLoanIn` 与 `IsTrialIn`。
- `Plugin.OpenChannelMap` 为无序 `ConcurrentDictionary`，且 `game:` 下存在多个含 `date`/`time` 的通道；读取当前游戏日期必须优先匹配精确名 `CurrentGameDate`/`Date`，否则度假期间会出现日期来回跳变。
- 单改球员官方 IGE 的 CA（不超过 PA）后，FM27 引擎会在后续训练周期自然把盈余 CA 分配为真实属性成长，无需手改 49 项属性。

## 变更与排错记录
- **2026-12-30 | v0.7.0 战术演化器升级 FM27 实测引擎模型（Meta Engine）**
  - **变更**：基于 150 万+ 场跨战术 FM27 实测数据集校准外场评分（80% 实测引擎分 + 20% 角色差异化，含双速协同、双速×弹跳协同、12 项弱属性 `Cap12` 截断）与双阶段位置熟练度（`0.68:0.32` IP 主导、前场 ST/AMC 强约束、前场无球与后场单客串放宽、多人低熟练度叠加惩罚），新增 `5.Tactic` 面板 `FM27 Meta` 开关并在报告中展示 `速/爆/耐/跳`。
  - **验证**：全部 50/50 项单元测试通过；对约克城 48 人实机快照离线验证 25ms 完成，自动换下低双速花瓶、首发均速 +0.40、均跳 +0.70。
  - **关键文件**：`TacticCore/RoleWeightCatalog.cs`、`TacticCore/PlayerEvaluator.cs`、`TacticCore/TacticEvolver.cs`、`TacticCore/TacticModels.cs`、`TacticCore/MatchdayLineupResolver.cs`、`TacticCore/TacticReportFormatter.cs`、`TacticManager.cs`、`OverlayUI.cs`。
- **2026-12-30 | v0.6.1 新增一线队 2× CA 成长并修复游戏日期抖动**
  - **现象**：直写球员 CA 叶子 `0:1,1:0,2:0,3:1,4:0` 时返回 `MaxValue=0` 被安全校验拦截；同时度假期间 `TrainingManager` 与成长扫描出现同周反复触发。
  - **根因**：① C++ 端仅在 `PlayerAttributeSections` 及其 4 级父节点被查询后才实例化叶子；② `TrainingManager.TryRefreshDateFromBindings()` 取了无序字典中首个含 `date`/`time` 的 `game:` 通道，混入了非当前日期通道。
  - **解法**：在 `PlayerGrowthManager.cs` 改为 Pin `PlayerAttributeSections` + 4 跳主干实例化与安全校验后写入，实机验证 `[BOOST OK] 98->99 => 100 [BindingsSet->Confirmed]`；在 `TrainingManager.cs` 按优先级锁定 `CurrentGameDate`/`Date` 消除日期抖动。
  - **关键文件**：`PlayerGrowthCore.cs`、`PlayerGrowthManager.cs`、`TrainingManager.cs`、`Plugin.cs`、`StaffEditorService.cs`、`OverlayUI.cs`、`tests/TacticCore.Tests/PlayerGrowthTests.cs`。
