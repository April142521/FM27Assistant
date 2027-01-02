# FM27 Training Scheduler (`v1.0.0`)

从 `FM27Assistant` 独立提取的超轻量 **BepInEx 6 (IL2CPP)** 训练日程自动排表插件，仅保留**赛程感知 5 形态自定义日程排表**，彻底移除职员/外租/跳赛/战术演化/2× CA 成长/个人训练/抓包模块及全部高频 Harmony 热路径 Hook。

## 零卡顿设计
- **无热路径 Hook**：不拦截 `Bindings.Update`、`OpenChannel`、`UpdateChannelData`、`SendEvent`、`ContinueManagerModule`。仅在启动时通过 `BindingSubsystem.Initialise` / `GameInteropSubsystem.Initialise`（及 `GameSubsystems.s_subsystems` 兜底）获取实例，并持久化订阅 `GameReference` 的 3 个全局属性（主教练、一线队、当前日期）。
- **隐藏零开销 UI**：逻辑宿主（`SchedulerHost`）与渲染组件（`SchedulerOverlayGui`）分离；按 `F9` 或点击右上角 `×` 隐藏后直接禁用 `OnGUI()`，且跳过 Win32 鼠标轮询。

## 快捷键与选项
| 快捷键 | 功能 |
| :--- | :--- |
| `F6` | 立即识别自定义日程并按赛程排表（未来 `8` / `16` 周） |
| `F9` | 显示 / 隐藏悬浮窗 |

- **Auto Weekly**（默认开启）：读档后静默记录当前周基线，换周或换俱乐部时自动刷新排表。
- **Weeks: 8 / 16**：切换向后排表周数（默认 `8`）。
- **U21/U18**（默认关闭）：是否同时同步青年队训练日程（开启时先处理梯队，最后回到一线队）。

> 配置文件与日志位于：`我的文档\Sports Interactive\Football Manager 27\FM27TrainingScheduler\`（`scheduler_config.txt`、`logs\scheduler_log.txt`）。

## 使用前提
将 5 形态 `.fmf` 训练包放入 `我的文档\Sports Interactive\Football Manager 27\schedules\`，并在游戏内「训练 → 概要 → 赛程重点 → 创建新计划 → 定制日程 → 载入」导入即可。

## 测试与编译部署
```powershell
dotnet test .\tests\FM27TrainingScheduler.Tests\FM27TrainingScheduler.Tests.csproj
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
（若游戏不在默认目录 `D:\steam\steamapps\common\Football Manager 27`，请传入 `-GameDir "你的路径"`。）
