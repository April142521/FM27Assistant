# FM27Assistant 开发与排错日志

## 已知坑与约束
- `game_plugin.dll` 带 Denuvo 反篡改（`.impdata`/`.xcode`），所有功能必须走官方 `SI.Bindable.Bindings` / `GameInteropSubsystem` / 官方 IGE 通道，禁止硬编码原生内存偏移。
- 官方 IGE 的 `EditorFieldReference` 由 C++ 懒加载，不能直接跳写叶子路径（会读出 `MaxValue=0`）；必须先 `OpenPinned` 父节（如 `PlayerAttributeSections`）并沿主干逐级查询子项后再写 `PropertyValue`。
- 球员 IGE 当前能力（CA）叶子固定位于 `0:1,1:0,2:0,3:1,4:0`（门将与外场通用），且 `PersonReference` 可免开 IGE 直接只读 `PlayerCurrentAbility`、`PlayerPotentialAbility`、`IsLoanIn` 与 `IsTrialIn`。
- `Plugin.OpenChannelMap` 为无序 `ConcurrentDictionary`，且 `game:` 下存在多个含 `date`/`time` 的通道；读取当前游戏日期必须优先匹配精确名 `CurrentGameDate`/`Date`，否则度假期间会出现日期来回跳变。
- 单改球员官方 IGE 的 CA（不超过 PA）后，FM27 引擎会在后续训练周期自然把盈余 CA 分配为真实属性成长，无需手改 49 项属性。
- `TrainingCalendar`、`TeamTraining`、`PlayerTraining` 均由 `game_plugin.dll` 懒加载，读写或派发训练事件前必须先通过 `OpenPinnedWithContext` 实例化并保持常驻，待事件派发完成后再释放。
- FM27 原生层对 `ContextID` 类型校验严格，传错类型（如手构 `ConditionRange`/`MonthIndex`）会直接触发原生闪退；读取自定义日程需先取 `TrainingScheduleCategoryDropdown` 原生 `DropdownItem` 并校验 `IsCustomSchedule == true`，读取 `PlayerTraining::AdditionalFocus` 需传 `Judge`（当前主教练 `PersonReference`）。
- `GameDate.m_packedDate` 低 8 位含当日时分；按周去重（`TrainingManager.GetMondayOf` 等）必须先按 `Year/Month/Day` 剥离时分，否则每次游戏时钟推进都会误判换周触发循环。
- `Plugin.CurrentTeamUid` 必须以 `game::GameCurrentManagerClubTeam` 为唯一权威来源，禁止用青年队训练通道覆盖；对 U18 接管训练可能诱发 FM27 界面上下文切向青年队（默认关闭 `IncludeYouthTeams`）。
- 对已在首发 11 人槽位（`0..10`）中的球员直接发送 `EventFmxSwapPlayers(InPossession=true)` 跨首发位交换，会只换有球位置而留下原无球分配导致阵型/角色交叉错位；必须先用一名一线队场下球员顶出目标槽位再落位。

## 变更与排错记录
- **2026-12-30 | v0.8.2 修复首发跨槽互换导致的有球/无球错位与跳赛兜底洗阵容**
  - **现象**：`APPLY TO SLOT 1` 后中前场 4 名球员有球/无球角色交叉错位（合并阵型图标歪斜）；按空格跳赛时 `Protect XI` 体检超时回退 `EventFmxQuickPick(true)` 把演化首发全部洗掉。
  - **根因**：① 直接对首发槽位（`0..10`）间发送 `EventFmxSwapPlayers(InPossession=true)` 会触发 FM27 双阶段跨位错配；② `MatchSkipManager` 超时兜底误调全队重排 `EventFmxQuickPick` 且 80% 体力门槛在一周双赛过于严苛。
  - **解法**：`TacticWriter` 在检测到目标首发位于另一首发槽位时，先以一线队场下替补顶出原槽位再落位；`MatchSkipManager` 开启 `Protect XI` 时兜底改发 `EventFmxQuickPickUnpickedOnly` 并放宽体检超时（比赛日体力轮换线保持 80%）；实机日志验证 `Evicted ... to preserve IP/OOP pairing` 与 `Evolved XI Protection (kept=9, swapped=2)` 零错位零洗阵容通过。
  - **关键文件**：`TacticWriter.cs`、`MatchSkipManager.cs`、`Plugin.cs`、`README.md`。
- **2026-12-30 | v0.8.1 修复青年队串台跳转、按周死循环与手动战术落位误换主力**
  - **现象**：同步 U18 训练后点击「战术」跳转青年队且右上角下场比赛变为 U18 赛程；同一天时钟推进时 `AutoMaintain` 与防挖角反复触发；赛后手动点 `APPLY TO SLOT 1` 将主力换下并塞入 U18 球员。
  - **根因**：① `SniffSessionFromRef` 用 U18 训练通道覆盖了 `CurrentTeamUid`，且对 U18 接管训练会污染游戏当前球队上下文；② `OnManualScheduleEvent` 拦截自身未来日程事件且 `GetMondayOf` 保留了 `m_packedDate` 时分位，导致时钟每次推进都被误判换周；③ 手动应用战术误套用了比赛日 80% 体力门槛并漏存位置熟练度。
  - **解法**：锁定 `CurrentTeamUid` 仅认 `GameCurrentManagerClubTeam`，默认关闭 `IncludeYouthTeams` 并先跑梯队再回归一线队；屏蔽自身日程回调、`GetMondayOf` 剥离时分、防挖角加同周去重；手动应用战术改用 `minConditionPct=0` 仅替伤停并补全熟练度落盘（57/57 单测通过）。
  - **关键文件**：`Plugin.cs`、`TrainingManager.cs`、`SmartTrainingManager.cs`、`TacticWriter.cs`、`TacticCore/MatchdayLineupResolver.cs`、`CoreTeamManager.cs`、`tests/TacticCore.Tests/MatchdayAndStoreTests.cs`。
- **2026-12-30 | v0.8.0 方案 B 智能训练总管（赛程感知 5 形态排表 + 5 档双倍强度 + 个人训练自动托管）**
  - **现象**：初版在读档瞬间 `AutoMaintain` 抢跑、未 Pin `TeamTraining` 且误传 `ConditionRange`/`MonthIndex` 触发原生闪退；`AdditionalFocus` 因缺少 `Judge` 上下文读出空值。
  - **根因**：`TeamTraining`/`Calendar`/`PlayerTraining` 为 C++ 懒加载控制器，且未知/手构 `ContextID` 类型会被原生层断言击穿；自定义日程未过滤 `IsCustomSchedule` 时会把内置季前 ID `#200052` 误当自定义日程下发。
  - **解法**：新增 `OpenPinnedWithContext` 实例化并延迟释放控制器，改用 `FixtureList + RemainingLeagueFixtures + GamesPlayedThisSeason` 纯赛程分类、用 `CategoryDropdown` 原生 `DropdownItem` + `IsCustomSchedule` 门禁识别自定义日程、传 `Judge = humanRef` 读写个人训练并精简 `1.Train` 为一键 `F6` 全自动布局；实机验证 1st+U21 共 16 周 5 形态排表、10 档强度、47/49 人速度/扑救与 6 名首发位置对齐全部零弹窗零闪退生效（56/56 单测通过）。
  - **关键文件**：`SmartTrainingCore.cs`、`SmartTrainingManager.cs`、`BindChannelClient.cs`、`FMProtocol.cs`、`TrainingManager.cs`、`SquadReader.cs`、`OverlayUI.cs`、`Plugin.cs`、`tests/TacticCore.Tests/SmartTrainingTests.cs`。
- **2026-12-30 | v0.7.0 战术演化器升级 FM27 实测引擎模型（Meta Engine）**
  - **变更**：基于 150 万+ 场跨战术 FM27 实测数据集校准外场评分（80% 实测引擎分 + 20% 角色差异化，含双速协同、双速×弹跳协同、12 项弱属性 `Cap12` 截断）与双阶段位置熟练度（`0.68:0.32` IP 主导、前场 ST/AMC 强约束、前场无球与后场单客串放宽、多人低熟练度叠加惩罚），新增 `5.Tactic` 面板 `FM27 Meta` 开关并在报告中展示 `速/爆/耐/跳`。
  - **验证**：全部 50/50 项单元测试通过；对约克城 48 人实机快照离线验证 25ms 完成，自动换下低双速花瓶、首发均速 +0.40、均跳 +0.70。
  - **关键文件**：`TacticCore/RoleWeightCatalog.cs`、`TacticCore/PlayerEvaluator.cs`、`TacticCore/TacticEvolver.cs`、`TacticCore/TacticModels.cs`、`TacticCore/MatchdayLineupResolver.cs`、`TacticCore/TacticReportFormatter.cs`、`TacticManager.cs`、`OverlayUI.cs`。
- **2026-12-30 | v0.6.1 新增一线队 2× CA 成长并修复游戏日期抖动**
  - **现象**：直写球员 CA 叶子 `0:1,1:0,2:0,3:1,4:0` 时返回 `MaxValue=0` 被安全校验拦截；同时度假期间 `TrainingManager` 与成长扫描出现同周反复触发。
  - **根因**：① C++ 端仅在 `PlayerAttributeSections` 及其 4 级父节点被查询后才实例化叶子；② `TrainingManager.TryRefreshDateFromBindings()` 取了无序字典中首个含 `date`/`time` 的 `game:` 通道，混入了非当前日期通道。
  - **解法**：在 `PlayerGrowthManager.cs` 改为 Pin `PlayerAttributeSections` + 4 跳主干实例化与安全校验后写入，实机验证 `[BOOST OK] 98->99 => 100 [BindingsSet->Confirmed]`；在 `TrainingManager.cs` 按优先级锁定 `CurrentGameDate`/`Date` 消除日期抖动。
  - **关键文件**：`PlayerGrowthCore.cs`、`PlayerGrowthManager.cs`、`TrainingManager.cs`、`Plugin.cs`、`StaffEditorService.cs`、`OverlayUI.cs`、`tests/TacticCore.Tests/PlayerGrowthTests.cs`。
