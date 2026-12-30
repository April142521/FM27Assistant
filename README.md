# FM27 Assistant (`v0.7.0`)

专为 **Football Manager 27（Steam PC 版）全托管玩法** 打造的 BepInEx 6 (IL2CPP) 私人辅助 Mod。  
基于 FM27 官方 `GameInteropSubsystem` / `SI.Bindable.Bindings` 通信协议与官方核武（IGE）通道实现，**无硬编码内存地址偏移**，抗小版本更新能力强。

> **前置条件**：需要已安装并启用 **FM27 官方游戏内编辑器（In-Game Editor）DLC**（职员模块与一线队 2× CA 成长模块需要）与 **BepInEx 6 (Unity IL2CPP x64)**。

---

## 核心功能模块

### 1. 训练日程自动托管 & 一线队 2× CA 成长（`1.Train`）
解决「训练托管给助教后自定义 `.fmf` 训练包会被覆盖」的痛点，并支持一线队专属成长加速：
- 保持一线队整体训练由插件托管，按自定义 ID 序列（如 Zergos v5 兼职 `1,2` 或全职 `1,2,3,4,5`）循环排布未来 **8 周（`F6`）** 或 **52 周（一整年）**。
- 内置 **自动侦测训练包 ID**：手动应用一次自定义训练包即可自动识别其 `UniqueId`，支持 `+ Add Last ID` / `Set = Last ID` / 预设一键切换。
- **每周自动维护（Auto-Maintain Weekly）**：随游戏日期推进自动续排未来训练，换队跳槽时自动接管新球队训练。
- **一线队 2× CA 成长加速（`2x CA Growth`）**：
  - 仅追踪当前执教一线队永久归属球员（默认 `Exclude Loans` 排除租入与试训球员，不给别家球队做嫁衣），新援加盟/提拔/出售/外租/跳槽换队均自动同步名单。
  - 日常通过 `PersonReference::PlayerCurrentAbility` 免开核武极速轮询（每 7 游戏天一次），仅在监测到自然 CA 增长时按需通过官方 IGE 补发等量 `+Δ`（严格不超过 `PA` 上限），由 FM27 引擎自然消化为属性成长。
  - 内置手动核武改 CA 实时拦截、异常跳变保护与最近 16 个日期快照回滚（防 S/L 读档误触发），完整明细记录于 `logs\player_growth_log.txt`。

### 2. 绝对忠诚满属性核心职员团（`2.Team`）
打造一支只忠于你、无论跳槽去哪级联赛都能随叫随到的顶级教练/管理团队：
- **Smart Learn 自动收录**：开启后，用官方核武「移至我的球队」拉入任意你喜欢的职员，插件会自动记录其 `PersonUID + 岗位 ID` 到 `core_team.txt`（真人职员 UID 跨档/跨更新永久通用）。
- **一键召唤 + 满属性锁死（`F7` / `SUMMON + MAX & LOCK ALL`）**：
  - 自动跳过已经在本队的职员（防止误触发解约新闻），并警告同岗位冲突。
  - 动态遍历官方 IGE 节点树：
    - **能力全满**：CA/PA `200`，教练/门将/精神/球探/医疗/管理属性全 `20`，**14 项全岗位适应度全 `20`**。
    - **绝对忠诚与防挖角**：忠诚/职业/抗压/适应/体育道德/情绪控制 `20`，雄心 `1`、争论 `1`，当前/国内/国际声望压低至 `100`（豪门不挖、低级联赛留得住）。
    - **合同锁定**：周薪 `£0/周`，各项涨薪条款 `0%`，合同到期自动拉满至当前年份 `+10 年`（自动按游戏上限裁剪），禁用退休、禁用合同到期离队、关闭主教练邀请放弃赔偿金。
    - **永久绑定关系**：自动把你（当前人类主教练）加入其「喜欢的人」列表。
- **Auto-Guard 自动护卫**：跳槽换队自动拉全队跟走 + 每周巡检防挖角。

### 3. 智能外租管家（`3.Loan`）
解决全托管下足球总监/外租总监因为纠结工资比例而拒掉优质锻炼报价的问题：
- **Auto-Zero Loan Terms**：在 TransferRoom 推荐租借（选择租借页签）时，自动把上场/未上场月费清零（`£0`）、上场/未上场工资承担比例清零（`0%`），大幅提高低级别和同级球队报价率。
- **智能评分与一键审批（忽略工资与费用）**：扫描当前活跃租借报价，严格按 **承诺出场时间（重要/常规首发 > 轮换 > 替补 > 边缘）+ 租期长度 + 杯赛资格 + 可召回条款** 评分，一键接受最优的 1–2 份报价并拒绝差报价，支持 `Auto-Approve` 自动审批。

### 4. 空格自动跳过比赛 & 演化首发保护（`4.Match`）
专为全托管玩家打造的「一路按空格过整赛季」体验：
- **默认/锁定「不使用比赛计划」（`-1`）**：严格按你的当前战术由满属性助教执行，避免内置预设擅自篡改心态/防线。
- **Spacebar Auto-Skip Match**：挂钩 `ContinueManagerModule`，在赛前提交阵容界面按**空格**（或点提交阵容）自动拦截进入球场，直接触发原生 **Instant Result（即时结果）**；想手打决赛时一键关掉开关即可。
- **Protect Evolved XI on Skip（演化首发保护）**：启用后，空格跳赛前不再盲目让助教 `QuickPick` 洗掉核心，而是实时体检并保留全部健康首发，仅客观替换伤病/停赛/极度疲劳槽位，再用 `EventFmxQuickPickUnpickedOnly` 补齐替补席。
- 支持 **`F5`** 一键立即跳过当前比赛。

### 5. 自由演化双阶段战术合成器（`5.Tactic`）
基于 FM27 原生有球/无球双阶段架构，在**尽可能让球队最强核心全部登场不坐板凳**的前提下最大化比赛胜率：
- **FM27 实测引擎评分模式（`FM27 Meta`，默认开启，可一键切回 `Classic` 写实权重）**：
  - 基于 FM27 150 万+ 场跨战术实测数据（5 战术相关性 `r = 0.962–0.975`）校准：80% 实测引擎胜率模型（速度 > 爆发 > 耐力 > 弹跳 > 预判 > 集中 ≈ 强壮 > 平衡 > 工作投入，含凹曲线短板惩罚、双速协同项、双速×弹跳中段协同项，以及 12 项「天花板 12」弱属性截断计分）+ 20% 角色专项区分。
  - 实测校准双阶段位置熟练度模型（IP 主导 `0.68:0.32`）：严格约束 `ST/AMC` 有球（`≥16`）、放宽前锋/边锋无球与中后场单人客串门槛，并引入多人低熟练度二次叠加惩罚防止整队崩盘。
- **全俱乐部青训扫描（`Youth U21/U18`）**：自动汇总一线队 + 预备队/U21 + U18 全部球员的 49 项真实属性、14 位置熟练度、惯用脚、伤病（`> 28 天` 长伤自动排除，不足 14 人时按确定性回退）与停赛状态；若青年队藏着强于一线队的妖人，自动提拔首发并标注 `[U21]`/`[U18]`。
- **两阶段自由演化（`< 150ms` 后台异步）**：
  - **Stage A（全阵型穷举筛选）**：遍历 FM27 全部 **60 套原生阵型** 的合法有球/无球组合（支持不对称阵型，可通过 `Allow Asymmetric` 开关控制），用精确匈牙利算法求解每套组合的最优 11 人站位，并强制执行无球防守底线。
  - **Stage B（模因进化协同优化）**：联合优化 11 名首发的 **有球角色 + 无球角色 + 球队心态 + 16 项高影响球队指令**，结合 FM27 引擎权重、位置/逆足契合度、阵型攻守协同与指令体能匹配度，生成差异化的 **Top 3 候选方案**。
- **干净一键落位（`APPLY TO SLOT 1..3`）**：清除旧个人指令与残留球队指令，独立写入有球/无球阵型、22 个双阶段角色、球队心态、16 项演化指令，并通过原生 `EventFmxSwapPlayers` 协议精准将 11 名首发逐一换上场并回读验证，最后自动补齐替补席。
- **中英文完整诊断报告**：完整首发角色表（含每人 `速/爆/耐/跳` 指标与低熟练度预警）、16 项指令明细、核心坐板凳原因及物理短板引援建议导出至 `logs\tactic_report.txt`。

### 6. 协议抓包与调试工具（`6.Dev`）
用于版本更新后的快速自检与适配：
- **Deep Record (`F8`)**：录制真实 `SendEvent` / `UpdateChannelData` / `TryGetActionHandler` 流量到 `我的文档\Sports Interactive\Football Manager 27\FM27Assistant\logs\spy_log_v4.txt`。
- **Live State Dump (`F10`)**：实时导出当前打开的 Bindings 通道与值快照（支持 `Squad/Tactic` 与 `Loan/Offer` 过滤）。

> **配置与名单持久化位置**：所有配置文件、`core_team.txt`、`tactic_config.txt`、`evolved_tactic_state.json`、`player_growth_config.txt`、`player_growth_state.json` 及 `logs/` 默认保存在 `我的文档\Sports Interactive\Football Manager 27\FM27Assistant\`，独立于 Steam 游戏目录，重装游戏或验证文件完整性也不会丢失。

---

## 快捷键一览

| 快捷键 | 功能 |
| :--- | :--- |
| `F5` | 立即跳过当前比赛（使用「不使用比赛计划」） |
| `F6` | 立即排布未来 8 周自定义训练计划 |
| `F7` | 一键召唤并满属性锁定全部核心职员 |
| `F8` | 开始 / 停止协议录制 |
| `F9` | 显示 / 隐藏插件悬浮窗（标题栏支持鼠标拖拽） |
| `F10` | 导出当前所有活跃通道快照 |

---

## 安装、编译与离线测试（换机 / 重装游戏恢复指南）

1. **安装 BepInEx 6 (IL2CPP)**：
   - 将 `BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794`（或更高版本）解压至 FM27 游戏根目录（与 `fm.exe` 同级）。
   - 通过 Steam 启动一次 FM27 并退回桌面，确认 `BepInEx\interop\` 目录已生成约 170+ 个 interop DLL。
2. **运行战术核心离线单元测试（需 `.NET 8 SDK`）**：
   ```powershell
   dotnet test .\tests\TacticCore.Tests\TacticCore.Tests.csproj
   ```
3. **编译并自动部署插件**：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```
   （如游戏不在默认路径 `D:\steam\steamapps\common\Football Manager 27`，传入 `-GameDir "你的路径"`。）
4. **导入 Zergos v5 训练包**：
   - 将 `.fmf` 训练包放入 `我的文档\Sports Interactive\Football Manager 27\schedules\`，在游戏内「训练 → 日程 → 载入」导入后，用 `1.Train` 页签设定轮换 ID 即可。

---

## 文件结构

| 文件 | 说明 |
| :--- | :--- |
| `Plugin.cs` | BepInEx 入口、Harmony 协议监听与会话上下文嗅探 |
| `FMProtocol.cs` | FM27 FourCC / PropertyID 常量与强类型消息/换人载荷构造器 |
| `BindChannelClient.cs` | 主线程安全异步 Bindings 读写（支持上下文）、Pin 常驻通道与延迟调度器 |
| `TrainingManager.cs` | 模块 B：自定义训练日程轮换与每周/换队自动维护 |
| `PlayerGrowthCore.cs` | 一线队 2× CA 成长纯 C# 状态机（差分计算、PA 封顶、阵容变动、S/L 日期回滚、防手改误触） |
| `PlayerGrowthManager.cs` | 一线队 2× CA 成长调度器（免 IGE 极速读取、租借排除与 4 跳 IGE 安全写入） |
| `CoreTeamManager.cs` | 模块 A：核心职员花名册、Smart Learn、防重复召唤与 Auto-Guard |
| `StaffEditorService.cs` | 模块 A：官方 IGE 节点树动态遍历、属性/合同/关系一键改造 |
| `LoanManager.cs` | 模块 C：租借条款自动清零、报价智能评分与自动审批 |
| `MatchSkipManager.cs` | 模块 D：空格自动跳过比赛、演化首发保护、锁定「不使用比赛计划」 |
| `SquadReader.cs` | 模块 E：全俱乐部一线队 + U21/U18 异步快照读取器 |
| `TacticWriter.cs` | 模块 E：双阶段阵型/角色/心态/16 项指令写入 + `EventFmxSwapPlayers` 精准首发落位 |
| `TacticManager.cs` | 模块 E：异步演化调度、配置/状态持久化与战术报告导出 |
| `TacticCore/` | 纯托管 C# 战术演化核心（零 Unity 依赖：60 阵型目录、89 角色权重、匈牙利算法、模因进化器、赛前首发解析与报告生成） |
| `tests/TacticCore.Tests/` | `.NET 8` + xUnit 离线单元测试与性能基准套件（50 项用例） |
| `OverlayUI.cs` | 纯 IMGUI + Win32 鼠标桥接 6 页签悬浮面板（兼容 Unity 6 InputSystem） |
| `build.ps1` | Roslyn `csc.exe` 一键编译与热替换部署脚本 |
| `core_team.txt` | 核心职员名单示例/备份（格式：`PersonUID|JobID|JobName|Note`） |
| `LICENSE` | MIT 开源协议 |

---

## 开源协议

本项目采用 [MIT License](LICENSE) 开源（仅公开源码供学习与个人自编译，不提供预编译二进制 Release）。
