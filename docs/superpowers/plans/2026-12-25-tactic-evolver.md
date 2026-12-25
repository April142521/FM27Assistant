# FM27Assistant Free Evolutionary Dual-Phase Tactic Synthesizer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Free Evolutionary Dual-Phase Tactic Synthesizer (`Module E`, v0.6.0) to `FM27Assistant` that reads First Team + Youth/Reserve squads via FM27's official bindings, evolves dual-phase (IP + OOP) tactics across all 63 native formations, 89 roles, Mentality, and 16 Team Instructions to field the club's strongest players while maximizing win rate, writes the chosen tactic cleanly into FM27, and upgrades `Module D` so Spacebar Auto-Skip protects the evolved XI.

**Architecture:** Decouple the system into a pure managed C# core under `TacticCore/` (zero Unity/IL2CPP dependencies, mirror enums matching `FM.UI.dll` numeric values, verified offline via a `.NET 8` xUnit test project under `tests/`) and a thin FM27 Unity/BepInEx runtime layer (`SquadReader.cs`, `TacticWriter.cs`, `TacticManager.cs`, `MatchSkipManager.cs`, `OverlayUI.cs`) wired after a mandatory Stage 0 live wire-protocol capture.

**Tech Stack:** C# (latest) compiled via Visual Studio Roslyn `csc.exe` (`build.ps1`) against FM27 BepInEx 6 IL2CPP interop DLLs (`FM.UI.dll`, `FM.GamePlugin.dll`, `SI.Bindable.dll`, `SI.Core.dll`, `System.Text.Json.dll`); `.NET 8 SDK` + `xUnit` for offline unit and benchmark tests; `git` / `gh` for source-only GitHub sync (`April142521/FM27Assistant`).

**Spec:** `d:\gemini\mods\fm27\FM27Assistant\docs\superpowers\specs\2026-12-25-tactic-evolver-design.md`

## Global Constraints

- **Official Interop Only:** All reads and writes go through `SI.Bindable.Bindings` (`BindChannelClient`) and `GameInteropSubsystem` (`FMProtocol`); zero native memory-offset hacks and zero `game_plugin.dll` binary patches.
- **Unity 6000.3 IL2CPP IMGUI Safety:** Pure `GUI.Box`, `GUI.Label`, `GUI.Button` + Win32 mouse bridge in `OverlayUI.cs` only; never use `GUILayout`, `GUI.TextField`, or `GUI.DrawTexture`. Keep overlay labels concise ASCII/English (Unity default font lacks CJK glyphs); write full Chinese/English labels to UTF-8 `logs/tactic_report.txt`.
- **Portable Storage:** Config in `Plugin.DataDir\tactic_config.txt`, persisted evolved XI state in `Plugin.DataDir\evolved_tactic_state.json`, snapshots and reports in `Plugin.LogDir\squad_snapshot.json` and `Plugin.LogDir\tactic_report.txt`. Zero hardcoded user paths.
- **Performance & Threading:** Evolution runs asynchronously via `System.Threading.Tasks.Task.Run` with deterministic seeding and finishes in `< 500 ms` on a 40-player club pool without stalling Unity's main thread.
- **Canonical Native Slots & Clean-Slate Write-Back:** Use FM27's canonical `0..10` slot-index pairing per native formation; every Apply clears pre-existing custom PIs (`EventFmxRevertPlayerInstructions`), resets non-evolved TIs to `*None`, activates target slot, and syncs `MatchSkipManager.LatestTacticRef`.
- **Publishing Rule:** Sync source-only changes to public MIT GitHub repo `April142521/FM27Assistant` (`main` branch); never publish compiled binary Releases.

## Review Focus

1. **Duplicate `PersonUid` across First Team and U21/U18 squads** (youth player marked available for reserves): deduplicate by `PersonUid` keeping the senior squad tag so no player is double-assigned or double-penalized. *(Pinned in Task 4 & Task 8)*
2. **Crisis squad with `< 14` eligible outfielders or `0` healthy GKs**: deterministic fallback order (`transfer-listed -> >28d injured by shortest recovery -> any remaining contracted player`) prevents empty/crash assignments and never places an outfielder in GK if any GK exists. *(Pinned in Task 4 & Task 5)*
3. **Player with all positional familiarities `< 12` (or all zero/missing familiarity)**: `BestScore` falls back to max familiarity without `NaN`/divide-by-zero, and `HungarianSolver` handles zero/negative/equal weights cleanly. *(Pinned in Task 2 & Task 4)*
4. **Matchday multi-absence cascade (starter + primary backup both unavailable, or candidate already locked into another slot)**: `MatchdayLineupResolver` guarantees 11 unique `PersonUid`s, keeps a GK in Slot 0, and falls back gracefully if zero fit backups remain. *(Pinned in Task 6)*
5. **Club switch or sold/loaned-out starter in persisted `evolved_tactic_state.json`**: mismatching `TeamUid` causes `MatchSkipManager` to ignore the stale plan and fall back to standard `EventFmxQuickPick`; a missing `PersonUid` in a matching team's plan is replaced cleanly by the best available squad player. *(Pinned in Task 6 & Task 10)*

---

## File Structure

- **Build & Repo Hygiene**
  - Modify: `build.ps1` (exclude `tests\`, `*\obj\*`, `*\bin\*` from mod DLL glob)
  - Modify: `.gitignore` (ignore `tests/bin/`, `tests/obj/`, `tactic_config.txt`, `evolved_tactic_state.json`)
- **Pure Managed C# Core (`TacticCore/` — zero Unity/IL2CPP imports)**
  - Create: `TacticCore/TacticModels.cs` — Mirror enums (`FmFormation`, `FmPositionId`, `FmIpRole`, `FmOopRole`, `FmMentality`, `FmTeamInstruction`, `FmTeamInstructionOption`) + DTOs (`SquadPlayer`, `SquadSnapshot`, `EvolutionOptions`, `EvolvedSlot`, `EvolvedTactic`, `EvolvedTacticState`, `TeamInstructionPlan`)
  - Create: `TacticCore/HungarianSolver.cs` — Exact `O(N^3)` maximum-weight rectangular assignment solver
  - Create: `TacticCore/FormationCatalog.cs` — All 63 active `FmFormation` canonical `0..10` slot geometries, 6×5 grid coords, IP↔OOP canonical transition legality, asymmetry flag, hard OOP defensive floor
  - Create: `TacticCore/RoleWeightCatalog.cs` — Legal position-to-role map, attribute weight vectors, rest-defense/lane/synergy tags for all 50 IP + 39 OOP roles
  - Create: `TacticCore/PlayerEvaluator.cs` — Club pool deduplication, `28d` eligibility + deterministic fallback, `RoleAttrScore`, `PosFactor`, `FootMod`, `Eff`, `BestScore` ranking
  - Create: `TacticCore/TacticEvolver.cs` — Stage A exhaustive legal `(F_ip, F_oop)` screening -> Stage B Memetic GA over roles/Mentality/16 TIs -> Stage C diverse Top-3 selection + recruitment diagnostics
  - Create: `TacticCore/MatchdayLineupResolver.cs` — Preserves fit evolved starters and replaces injured/suspended/fatigued/missing slots objectively via `PlayerEvaluator`
  - Create: `TacticCore/TacticReportFormatter.cs` — Full UTF-8 Chinese/English report formatter for `logs/tactic_report.txt`
  - Create: `TacticCore/EvolvedTacticStore.cs` — Pure JSON serialization/deserialization for `evolved_tactic_state.json` and `squad_snapshot.json`
- **Offline `.NET 8` Test Suite (`tests/TacticCore.Tests/`)**
  - Create: `tests/TacticCore.Tests/TacticCore.Tests.csproj` (compiles `../../TacticCore/*.cs` directly with `xUnit`)
  - Create: `tests/TacticCore.Tests/TestSquadFactory.cs` (reusable synthetic club builders: Merthyr-style semi-pro, 4-ST/0-winger, 3-CB+WB, slow-CB, hidden U18 wonderkid, crisis squad)
  - Create: `tests/TacticCore.Tests/HungarianSolverTests.cs`
  - Create: `tests/TacticCore.Tests/FormationCatalogTests.cs`
  - Create: `tests/TacticCore.Tests/PlayerEvaluatorTests.cs`
  - Create: `tests/TacticCore.Tests/TacticEvolverTests.cs`
  - Create: `tests/TacticCore.Tests/MatchdayAndStoreTests.cs`
- **FM27 Runtime Integration (Unity / BepInEx layer)**
  - Modify: `FMProtocol.cs` — Verified Stage 0 PropertyIDs, `ClubReference`/`TeamReference` builders, tactic event payload builders
  - Create: `SquadReader.cs` — Async club-wide `BindChannelClient` reader (First Team + U21/U18 sub-teams) -> `SquadSnapshot`
  - Create: `TacticWriter.cs` — Throttled clean-slate tactic writer (clear PIs, reset non-evolved TIs, set/activate slot, IP/OOP formations, 11 IP & OOP roles, Mentality, 16 TIs, pick live XI + `EventFmxQuickPickUnpickedOnly` bench)
  - Create: `TacticManager.cs` — Orchestrates async `SquadReader` -> background `Task.Run(TacticEvolver.Evolve)` -> `TacticWriter` + `tactic_config.txt` + `evolved_tactic_state.json` + `tactic_report.txt`
  - Modify: `MatchSkipManager.cs` — Add `PreserveEvolvedXiOnSkip` mode delegating pre-skip lineup resolution to `MatchdayLineupResolver` before `ProcessInstantResult`
  - Modify: `OverlayUI.cs` — Widen panel to `475x525`, 6-tab bar (`1.Train`..`5.Tactic`, `6.Dev`), add `DrawTacticTab` and update `DrawMatchSkipTab` / `DrawSpyTab`
  - Modify: `Plugin.cs` — Bump version to `0.6.0`, load `TacticManager.LoadConfig()` / `LoadSavedPlan()`, broaden `DumpLiveState` filters for squad/tactic recon
  - Modify: `README.md` — Document Module E (`5.Tactic`), Module D evolved-XI protection, and build/test commands

---

### Task 1: Build Hygiene, `.NET 8` Test Harness & Pure-C# Domain Models

**Files:**
- Modify: `build.ps1:25-33`
- Modify: `.gitignore`
- Create: `TacticCore/TacticModels.cs`
- Create: `tests/TacticCore.Tests/TacticCore.Tests.csproj`
- Test: `tests/TacticCore.Tests/DomainModelTests.cs`

**Interfaces:**
- Consumes: Exact numeric enum values from `FM.UI.dll` (`FM.UI.Formation`, `FMPositionHelper.PositionID`, `InPossessionRole`, `OutOfPossessionRole`, `TacticMentalities`, `TacticTeamInstructions`, `TacticTeamInstructionOptions`).
- Produces:
  - Namespace `FM27Assistant.TacticCore`
  - Mirror enums: `FmFormation : int` (all 63 active values), `FmPositionId : int` (`None=0`, `GK=1`..`STL=24`), `FmIpRole : ulong` (50 real roles), `FmOopRole : ulong` (39 real roles), `FmMentality : int` (`1..7`), `FmTeamInstruction : int`, `FmTeamInstructionOption : uint`
  - `enum SquadTier { FirstTeam, ReserveOrU21, YouthU18 }`
  - `sealed class PlayerAttributes` (36 outfield + 13 GK `int` fields in `1..20`, plus `int LeftFoot`, `int RightFoot`)
  - `sealed class SquadPlayer` (`int PersonUid`, `string Name`, `int Age`, `SquadTier Tier`, `int SourceTeamUid`, `PlayerAttributes Attrs`, `int[] PositionFamiliarity` length 25 indexed by `(int)FmPositionId`, `bool IsInjured`, `int InjuryDaysRemaining`, `bool IsSuspended`, `int ConditionPct`, `bool IsHeavyFatigue`, `bool IsLoanedIn`, `bool IsLoanedOut`, `bool IsTrialist`, `bool IsTransferListed`, `bool IsLeaving`, `bool IsIneligible`)
  - `sealed class SquadSnapshot` (`int ClubUid`, `int FirstTeamUid`, `string ClubName`, `string CapturedAtIso`, `List<SquadPlayer> Players`)
  - `sealed class EvolutionOptions` (`bool AllowAsymmetric = true`, `bool IncludeYouthAndReserves = true`, `int Seed = 20261225`, `int Generations = 35`, `int PopulationSize = 60`, `int InjuryExcludeDays = 28`)
  - `sealed class TeamInstructionPlan` (`FmMentality Mentality`, `Dictionary<FmTeamInstruction, FmTeamInstructionOption> Options`)
  - `sealed class EvolvedSlot` (`int SlotIndex`, `int PlayerUid`, `string PlayerName`, `SquadTier PlayerTier`, `FmPositionId IpPos`, `FmPositionId OopPos`, `FmIpRole IpRole`, `FmOopRole OopRole`, `double IpEff`, `double OopEff`, `double CombinedEff`)
  - `sealed class BenchedStarInfo` (`int PlayerUid`, `string Name`, `SquadTier Tier`, `int IntrinsicRank`, `double BestScore`, `string Reason`)
  - `sealed class RecruitmentGap` (`FmPositionId TargetPos`, `string ProfileSummary`, `double CurrentWeakestScore`, `double EstimatedGain`)
  - `sealed class EvolvedTactic` (`int Rank`, `FmFormation IpFormation`, `FmFormation OopFormation`, `EvolvedSlot[] Slots` length 11, `TeamInstructionPlan Instructions`, `double TotalScore`, `double StarterEffScore`, `double StarPreservationScore`, `double StructureSynergyScore`, `double TiFitScore`, `double AvgStarterFitPct`, `int StarsOnPitch`, `int TotalTrackedStars`, `int YouthPromotedCount`, `List<BenchedStarInfo> BenchedStars`, `List<RecruitmentGap> RecruitmentGaps`, `string SummaryLine`)
  - `sealed class EvolvedTacticState` (`int ClubUid`, `int TeamUid`, `int TacticSlot`, `FmFormation IpFormation`, `FmFormation OopFormation`, `EvolvedSlot[] Slots`, `TeamInstructionPlan Instructions`, `string SavedAtIso`)

- [ ] **Step 1: Update `build.ps1` and `.gitignore`**

Exclude `tests\`, `\obj\`, and `\bin\` in `build.ps1`'s `$csFiles` glob so `build.ps1` compiles `TacticCore\*.cs` into `FM27Assistant.dll` without pulling in xUnit test files. Add `tests/bin/`, `tests/obj/`, `tactic_config.txt`, `evolved_tactic_state.json` to `.gitignore`.

- [ ] **Step 2: Create `tests/TacticCore.Tests/TacticCore.Tests.csproj` and failing `DomainModelTests.cs`**

Create a `.NET 8` xUnit test project that compiles `..\..\TacticCore\*.cs` via `<Compile Include="..\..\TacticCore\*.cs" LinkBase="TacticCore" />`. Write `DomainModelTests.cs` asserting:
- `Enum.GetValues<FmFormation>()` has 63 active formations (excluding `NotSet = 0`), including `Formation4231DMWide = 29`, `Formation4141DMAsymmetricAMR = 50`, `Formation3241 = 65`.
- `Enum.GetValues<FmIpRole>()` has 50 non-zero roles (`Goalkeeper = 1UL`, `InsideForward = 134217728UL`, `MidfieldPlaymaker = 144115188075855872UL`).
- `Enum.GetValues<FmOopRole>()` has 39 non-zero roles (`OPGoalkeeper = 1UL`, `OPSplittingOutletCentreForward = 35184372088832UL`).
- `FmTeamInstructionOption` preserves exact FM27 uint IDs (`PassingStyleShorter = 1146434657u`, `DefenceTransitionCounterpress = 928473934u`, `LineOfEngagementHigh = 2033537859u`).
- `SquadPlayer.GetFamiliarity(FmPositionId.None)` returns `0` safely without throwing.

- [ ] **Step 3: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj`
Expected: FAIL (missing `TacticModels.cs` types).

- [ ] **Step 4: Implement `TacticCore/TacticModels.cs`**

Define all mirror enums with exact numeric values verified against `FM.UI.dll` and all pure-C# DTO classes listed in **Interfaces** above. Add `SquadPlayer.GetFamiliarity(FmPositionId pos)` with bounds guard.

- [ ] **Step 5: Verify offline tests AND mod DLL build both pass**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj ; powershell -ExecutionPolicy Bypass -File d:\gemini\mods\fm27\FM27Assistant\build.ps1`
Expected: `DomainModelTests` PASS and `FM27Assistant.dll` compiles with 0 errors.

- [ ] **Step 6: Sync / commit milestone**

Record task completion (if git initialized locally, `git add` & `git commit -m "feat(tactic): add TacticCore models and .NET 8 test harness"`).

---

### Task 2: Exact Hungarian Assignment Solver (`HungarianSolver`)

**Files:**
- Create: `TacticCore/HungarianSolver.cs`
- Test: `tests/TacticCore.Tests/HungarianSolverTests.cs`

**Interfaces:**
- Consumes: None (pure math utility in `FM27Assistant.TacticCore`).
- Produces:
  - `public static class HungarianSolver`
  - `public readonly struct AssignmentResult { public readonly int[] ColForRow; public readonly double TotalWeight; }`
  - `public static AssignmentResult SolveMaxWeight(double[,] weights)` — Given an `R × C` weight matrix (`R <= C`), returns globally optimal 1-to-1 column index `ColForRow[r]` (`0 <= col < C`, all distinct) maximizing `sum(weights[r, ColForRow[r]])`. Also handles `R > C` gracefully by returning `-1` for unassigned rows.

- [ ] **Step 1: Write failing tests in `tests/TacticCore.Tests/HungarianSolverTests.cs`**

Write tests covering:
- `SolveMaxWeight_MatchesBruteForce_On50RandomRectangularMatrices` (`5×8` and `6×7` random positive/zero/negative weight matrices compared against exact brute-force permutation optimum within `1e-9`).
- `SolveMaxWeight_HandlesAllZeroAndEqualMatrix` (Review Focus #3: `10×15` all-zero and all-equal matrices return 10 distinct valid indices with exact sum and never loop infinitely).
- `SolveMaxWeight_HandlesLargeNegativeForbiddenWeights` (forbidden entries at `-1e6` are never picked when valid entries exist).
- `SolveMaxWeight_HandlesMoreRowsThanCols` (`5×3` matrix assigns 3 unique columns and `-1` to remaining 2 rows).
- `SolveMaxWeight_10x20PerformanceUnder1Ms` (1,000 solves of `10×20` finish in `< 150 ms`).

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter HungarianSolverTests`
Expected: FAIL (`HungarianSolver` not found).

- [ ] **Step 3: Implement `TacticCore/HungarianSolver.cs`**

Implement the standard Jonker-Volgenant / Kuhn-Munkres potential-based `O(R^2 * C)` Hungarian algorithm converting maximization to minimization via `cost[r, c] = maxWeight - weights[r, c]` with 1-indexed potentials (`u`, `v`, `p`, `way`) and safe `NaN`/infinity sanitization.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter HungarianSolverTests`
Expected: All 5 tests PASS.

---

### Task 3: 63-Formation Canonical Catalog & Dual-Phase Legality (`FormationCatalog`)

**Files:**
- Create: `TacticCore/FormationCatalog.cs`
- Test: `tests/TacticCore.Tests/FormationCatalogTests.cs`

**Interfaces:**
- Consumes: `FmFormation`, `FmPositionId` from `TacticCore/TacticModels.cs`.
- Produces:
  - `public readonly struct PitchCoord { public readonly int Row; public readonly int Col; }` (`Row`: `0=GK, 1=D, 2=DM/WB, 3=M, 4=AM, 5=ST`; `Col`: `0=L, 1=CL, 2=C, 3=CR, 4=R`)
  - `public sealed class FormationDef` (`FmFormation Id`, `string CodeName`, `string DisplayName`, `FmPositionId[] Slots` length 11 with `Slots[0] == GK`, `bool IsAsymmetric`, `bool PassesOopDefensiveFloor`)
  - `public readonly struct FormationPair { public readonly FormationDef Ip; public readonly FormationDef Oop; public readonly int MaxSlotDistance; public readonly int TotalSlotDistance; }`
  - `public static class FormationCatalog`
    - `public static PitchCoord GetCoord(FmPositionId pos)`
    - `public static int GridDistance(FmPositionId a, FmPositionId b)`
    - `public static IReadOnlyList<FormationDef> AllFormations { get; }` (63 active formations)
    - `public static FormationDef Get(FmFormation id)`
    - `public static IReadOnlyList<FormationPair> GetLegalPairs(bool allowAsymmetric)`
    - `public static bool IsCanonicalPairLegal(FormationDef ip, FormationDef oop)`

- [ ] **Step 1: Write failing tests in `tests/TacticCore.Tests/FormationCatalogTests.cs`**

Write tests asserting:
- `All63Formations_HaveExactly11UniquePositions_WithGkAtSlot0`: every active `FmFormation` exists in `AllFormations`, `Slots.Length == 11`, `Slots[0] == FmPositionId.GK`, slots `1..10` are distinct outfield positions (`>= DR && <= STL`).
- `PassesOopDefensiveFloor_RejectsTwoDefenderShapes_AcceptsBack3AndBack4`: `Formation235` and `Formation244` have `PassesOopDefensiveFloor == false` (so they may appear in IP only, NEVER in OOP!), while `Formation442`, `Formation4231DMWide`, `Formation3421`, `Formation532WB`, `Formation352` pass OOP defensive floor.
- `AsymmetricFormations_AreFlaggedAndFilteredWhenDisabled`: `Formation4141DMAsymmetricAMR` and `Formation4141DMAsymmetricAML` have `IsAsymmetric == true` and are excluded when `GetLegalPairs(allowAsymmetric: false)`.
- `CanonicalPairLegality_EnforcesTransitionEnvelope`: identical pairs `(F, F)` are always legal when `F.PassesOopDefensiveFloor`; aggressive IP shapes like `(Formation325, Formation442)` or `(Formation4231DMWide, Formation442)` are legal when canonical slots stay within `|dRow| <= 2, |dCol| <= 1, Manhattan <= 2`; extreme teleportation pairs are rejected.
- `LegalPairsCount_IsSubstantialAndFast`: `GetLegalPairs(true).Count >= 120` and builds in `< 50 ms`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter FormationCatalogTests`
Expected: FAIL (`FormationCatalog` not found).

- [ ] **Step 3: Implement `TacticCore/FormationCatalog.cs`**

Define all 63 active `FmFormation` geometries using consistent canonical `0..10` ordering (`0=GK`, defense left-to-right, midfield left-to-right, attack left-to-right — marked clearly so Stage 0 live verification can reconcile any formation whose native FM27 slot order differs). Implement `GetCoord`, `IsAsymmetric` check (mirror-column symmetry check across `col <-> 4 - col`), `PassesOopDefensiveFloor` (exact spec rules: `>= 3` in Row 1 OR `>= 3` CBs + WBs; `>= 2` CBs; both flanks `col 0` and `col 4` covered in Rows 1–3; `>= 1` central spine protector in Rows 2–3), and cached `GetLegalPairs(bool allowAsymmetric)`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter FormationCatalogTests`
Expected: All 5 tests PASS.

---

### Task 4: 89-Role Attribute Weight Catalog & Objective Player Evaluator

**Files:**
- Create: `TacticCore/RoleWeightCatalog.cs`
- Create: `TacticCore/PlayerEvaluator.cs`
- Create: `tests/TacticCore.Tests/TestSquadFactory.cs`
- Test: `tests/TacticCore.Tests/PlayerEvaluatorTests.cs`

**Interfaces:**
- Consumes: `TacticCore/TacticModels.cs`, `FormationCatalog.GetCoord` from `TacticCore/FormationCatalog.cs`.
- Produces:
  - `public enum AttackLane { LeftWide, LeftHalfSpace, Central, RightHalfSpace, RightWide }`
  - `public sealed class IpRoleMeta` (`FmIpRole Role`, `string ShortName`, `string ZhName`, `bool IsRestDefense`, `bool IsCreator`, `bool IsBoxThreat`, `bool ProvidesWidth`, `bool PrefersInvertedFoot`, `bool PrefersSameFoot`, `int LaneOffset` `-1/0/+1` relative to slot side, `Func<PlayerAttributes, double> ScoreFn`)
  - `public sealed class OopRoleMeta` (`FmOopRole Role`, `string ShortName`, `string ZhName`, `bool IsAggressivePresser`, `bool IsCoverOrScreen`, `bool IsSweeperGk`, `bool IsLineGk`, `Func<PlayerAttributes, double> ScoreFn`)
  - `public static class RoleWeightCatalog`
    - `public static IReadOnlyList<FmIpRole> GetLegalIpRoles(FmPositionId pos)`
    - `public static IReadOnlyList<FmOopRole> GetLegalOopRoles(FmPositionId pos)`
    - `public static IpRoleMeta GetIpMeta(FmIpRole role)`
    - `public static OopRoleMeta GetOopMeta(FmOopRole role)`
  - `public sealed class EvaluatedPlayer` (`SquadPlayer Source`, `bool IsGoalkeeper`, `double BestScore`, `FmPositionId BestPosition`, `int IntrinsicRank`, `double[] BestIpByPos` length 25, `double[] BestOopByPos` length 25, `FmIpRole[] BestIpRoleByPos` length 25, `FmOopRole[] BestOopRoleByPos` length 25)
  - `public sealed class EligiblePool` (`List<EvaluatedPlayer> Goalkeepers`, `List<EvaluatedPlayer> Outfielders`, `List<SquadPlayer> Excluded`, `bool UsedFallback`)
  - `public static class PlayerEvaluator`
    - `public static EligiblePool BuildEligiblePool(SquadSnapshot snapshot, EvolutionOptions options)`
    - `public static double EvaluateIpRole(SquadPlayer player, FmPositionId pos, FmIpRole role)`
    - `public static double EvaluateOopRole(SquadPlayer player, FmPositionId pos, FmOopRole role)`
    - `public static double EvaluateDualSlot(SquadPlayer player, FmPositionId ipPos, FmIpRole ipRole, FmPositionId oopPos, FmOopRole oopRole)`
    - `public static double GetPosFactor(int familiarity, bool playerIsGk, FmPositionId pos)`

- [ ] **Step 1: Create `TestSquadFactory.cs` and failing `tests/TacticCore.Tests/PlayerEvaluatorTests.cs`**

Include helper builders in `TestSquadFactory.cs` for realistic squads (all 6 spec fixtures: Merthyr semi-pro, 4-ST/0-winger, 3-CB+WB, slow-CB, hidden U18 wonderkid, crisis squad).
Write tests in `PlayerEvaluatorTests.cs` asserting:
- `All24Positions_HaveAtLeastOneLegalIpAndOopRole_AndAll89RolesHaveMeta`: every `FmPositionId` (`GK..STL`) has `>= 1` legal IP role and `>= 1` legal OOP role, and every non-zero enum value in `FmIpRole` (50) and `FmOopRole` (39) has metadata and scores in `[0, 100]`.
- `PosFactor_MatchesExactSpecTable_AndForbidsGkOutfieldSwap`: Natural(18)=`1.00`, Accomplished(15)=`0.95`, Competent(12)=`0.87`, Unconvincing(9)=`0.74`, Awkward(5)=`0.58`, Makeshift(1)=`0.35`, GK↔Outfield=`0.00`.
- `FootMod_RewardsInvertedRightFootAtAML_AndSameFootWinger`: right-footed AML (`Right=20, Left=6`) scores higher at `InsideForward` (`+2.5%` vs `-2%`) than left-footed twin, and lower at touchline `Winger`.
- `BuildEligiblePool_DeduplicatesPersonUidAcrossFirstTeamAndU21` *(Review Focus #1)*: duplicate `PersonUid` appearing in both `FirstTeam` and `ReserveOrU21` appears once in pool with `SquadTier.FirstTeam`.
- `BuildEligiblePool_Enforces28DayCutoff_LoanRules_AndYouthToggle`: `<=28d` injured included; `>28d` excluded; `LoanedIn` included; `LoanedOut` and `Trialist` excluded; `IncludeYouthAndReserves=false` excludes `YouthU18`/`ReserveOrU21`; `IncludeYouthAndReserves=true` includes them.
- `BuildEligiblePool_CrisisSquadTriggersDeterministicFallback` *(Review Focus #2)*: squad with only 10 healthy outfielders + 2 transfer-listed + 3 `>28d` injured (35d, 60d, 90d) re-includes transfer-listed first, then 35d & 60d injured, setting `UsedFallback == true` and yielding 14 outfielders; 0 healthy GKs falls back to injured GK.
- `EvaluatePlayer_ZeroFamiliarityDoesNotProduceNaN` *(Review Focus #3)*: player with all-zero familiarity gets finite `BestScore >= 0` and valid `BestPosition` without throwing.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter PlayerEvaluatorTests`
Expected: FAIL (`RoleWeightCatalog` / `PlayerEvaluator` not found).

- [ ] **Step 3: Implement `TacticCore/RoleWeightCatalog.cs` and `TacticCore/PlayerEvaluator.cs`**

- In `RoleWeightCatalog.cs`: map every `FmPositionId` (`GK..STL`) to its legal FM27 `FmIpRole[]` and `FmOopRole[]`; define key (`3.0`), preferable (`1.5`), and FM27 Match-Engine Physical/Mental Baseline weights (`Acceleration`, `Pace`, `Agility`, `Anticipation`, `Decisions`, `WorkRate`, `Stamina`, `Concentration` for outfield; `Reflexes`, `Agility`, `OneOnOnes`, `Handling`, `Positioning`, `AerialReach` for GK) normalized to `[0, 100]`, plus structural tags (`IsRestDefense`, `IsCreator`, `IsBoxThreat`, `ProvidesWidth`, `PrefersInvertedFoot`, `PrefersSameFoot`, `IsAggressivePresser`, `IsCoverOrScreen`, `IsSweeperGk`, `IsLineGk`) and Chinese/English short names for all 89 roles.
- In `PlayerEvaluator.cs`: implement deduplication, `28d` eligibility + deterministic fallback order, `GetPosFactor`, `FootMod`, `EvaluateIpRole`, `EvaluateOopRole`, `EvaluateDualSlot` (`0.55 * ip + 0.45 * oop`), and `BestScore` / `IntrinsicRank` calculation.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter PlayerEvaluatorTests`
Expected: All 7 tests PASS.

---

### Task 5: Free Evolutionary Dual-Phase Tactic Synthesizer (`TacticEvolver`)

**Files:**
- Create: `TacticCore/TacticEvolver.cs`
- Test: `tests/TacticCore.Tests/TacticEvolverTests.cs`

**Interfaces:**
- Consumes: `TacticModels.cs`, `HungarianSolver`, `FormationCatalog`, `RoleWeightCatalog`, `PlayerEvaluator`.
- Produces:
  - `public sealed class EvolutionResult` (`List<EvolvedTactic> TopCandidates` up to 3, `EligiblePool Pool`, `long ElapsedMs`, `int LegalPairsScreened`, `string DiagnosticNote`)
  - `public static class TacticEvolver`
    - `public static readonly FmTeamInstruction[] EvolvedTiAxes` (exact 16 axes from spec)
    - `public static readonly FmTeamInstruction[] NeutralResetTiAxes` (remaining situational axes reset to `*None` on apply)
    - `public static EvolutionResult Evolve(SquadSnapshot snapshot, EvolutionOptions options = null)`

- [ ] **Step 1: Write failing tests in `tests/TacticCore.Tests/TacticEvolverTests.cs`**

Write the full 6-fixture + invariant benchmark suite pinned by Spec Section 6 and Review Focus #2:
- `Evolve_IsDeterministic_AndCompletesUnder500Ms`: two runs on a 35-player club with identical seed return identical Top-3 formations, roles, TIs, and scores (within `1e-9`), with `ElapsedMs < 500`, and all 3 candidates have distinct `(IpFormation, OopFormation)` pairs and 11 unique players (GK in Slot 0).
- `Evolve_FourStrikerZeroWingerSquad_RespectsDefensiveFloor_AndReportsBenchedStarAndWingGap`: on the 4-ST/0-winger fixture, Top 1 OOP formation passes defensive floor (`>= 3` defenders, never 2-back), maximizes stars fielded (e.g. narrow 2-ST or 3-ST shape), lists any omitted top striker in `BenchedStars` with a non-empty reason, and reports a recruitment gap.
- `Evolve_ThreeEliteCbAndWingbacksSquad_EmergesThreeOrFiveBack`: on the 3-elite-CB + elite-WB fixture, Top 1 selects a 3-CB/5-back formation (at least 3 CBs in IP or OOP) and starts all 3 elite CBs + both WBs.
- `Evolve_SlowCbLowStaminaLowerLeagueSquad_AvoidsSuicidalHighLineAndMaxPress`: on the slow-CB (Pace/Acc `7..9`) + low-stamina (`8..10`) fixture, Top 1 does NOT set `DefensiveLineMuchHigher` + `PressingIntensityMuchHigher`, and does NOT set `PlayThroughPress` + `BeMoreExpressive`.
- `Evolve_ElitePhysicalTechnicalSquad_UnlocksProactiveAttackingPressing`: on an elite Premier League fixture (Pace/Stamina/Passing `15..18`), Top 1 selects `Positive`/`Attacking` mentality, `Higher`/`MuchHigher` line or engagement, and `Counterpress`.
- `Evolve_HiddenU18Wonderkid_GetsPromotedIntoStartingXI`: when an 18-year-old `YouthU18` winger has elite attributes outscoring senior wingers, Top 1 includes the wonderkid in `Slots` with `PlayerTier == SquadTier.YouthU18` and `YouthPromotedCount >= 1`; disabling `IncludeYouthAndReserves` excludes them.
- `Evolve_CrisisTinySquad_DoesNotCrash_AndKeepsGkInSlot0` *(Review Focus #2)*: on a crisis squad (`11` healthy players + injured/listed fallback), `Evolve` succeeds cleanly with 11 unique players and GK at Slot 0.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter TacticEvolverTests`
Expected: FAIL (`TacticEvolver` not found).

- [ ] **Step 3: Implement `TacticCore/TacticEvolver.cs`**

Implement the 3-stage algorithm specified in Spec Section 5.4:
- **Stage A (Exhaustive Screening)**: Build `EligiblePool` (`Top 3 GKs + Top 20 Outfielders`), screen all `FormationCatalog.GetLegalPairs(options.AllowAsymmetric)` using `HungarianSolver.SolveMaxWeight` on the `10 × K` matrix (`0.55 * BestIp + 0.45 * BestOop`, `1.20x` weight on top-3 intrinsic stars), score with star-benching penalty + structural prior, and pick Top 24 diverse `(F_ip, F_oop)` seeds (max 4 per IP or OOP formation).
- **Stage B (Memetic Evolutionary Co-Optimization)**: Seed `PopulationSize` (60) genomes from Top 24 pairs (each initialized with attribute-best roles + heuristic squad-derived Mentality & 16 TIs, plus varied mutations); run `Generations` (35) of tournament selection, role/TI crossover, targeted mutation (slot-player swap, legal IP/OOP role mutation, TI/Mentality nudge, benched-star insertion + local repair), elitism, and 1-step greedy local polish on top elites.
  - Exact fitness weights from spec: `45%` Strongest XI Effective Ability (`1.25x` on top-3 stars) + `15%` Star Preservation (`-penalty` per omitted top-10 outfielder) + `25%` Structure & Role Synergy (Rest Defense `>= 3`, 5-lane IP coverage `>= 4` & anti-crowding `< 3` per lane, Creator/Finisher/Width balance, OOP press/cover synergy & GK sweeper/line alignment) + `15%` Squad-to-TI Fit & FM27 Engine Meta alignment across Mentality + all 16 `EvolvedTiAxes`.
- **Stage C (Diverse Top 3 & Diagnostics)**: Select Top 3 candidates with distinct `(IpFormation, OopFormation)` pairs; populate `BenchedStars` (any omitted top-10 outfielder with reason) and `RecruitmentGaps` (top 2 weakest starter slots + estimated marginal gain).

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter TacticEvolverTests`
Expected: All 7 tests PASS and runtime assertion `< 500 ms` passes with comfortable margin.

---

### Task 6: Matchday Lineup Resolver, Bilingual Report Formatter & State Persistence

**Files:**
- Create: `TacticCore/MatchdayLineupResolver.cs`
- Create: `TacticCore/TacticReportFormatter.cs`
- Create: `TacticCore/EvolvedTacticStore.cs`
- Test: `tests/TacticCore.Tests/MatchdayAndStoreTests.cs`

**Interfaces:**
- Consumes: `TacticModels.cs`, `RoleWeightCatalog`, `PlayerEvaluator`.
- Produces:
  - `public sealed class MatchdayResolution` (`int[] StarterUids` length 11, `List<string> SwapNotes`, `int PreservedCount`, `int SwappedCount`, `bool Valid`)
  - `public static class MatchdayLineupResolver`
    - `public static MatchdayResolution Resolve(EvolvedTacticState savedState, SquadSnapshot liveSquad, bool includeYouthAndReserves, int minConditionPct = 80)`
  - `public static class TacticReportFormatter`
    - `public static string FormatReport(SquadSnapshot snapshot, EvolutionResult result)` — Full UTF-8 Chinese/English report with `[U21]`/`[U18]` tags, 11-player dual-phase table, Mentality + 16 TIs, benched stars, and recruitment advice.
  - `public static class EvolvedTacticStore`
    - `public static void SaveState(string path, EvolvedTacticState state)`
    - `public static EvolvedTacticState LoadState(string path)`
    - `public static void SaveSnapshot(string path, SquadSnapshot snapshot)`
    - `public static SquadSnapshot LoadSnapshot(string path)`

- [ ] **Step 1: Write failing tests in `tests/TacticCore.Tests/MatchdayAndStoreTests.cs`**

Write tests asserting:
- `Resolve_PreservesAll11HealthyEvolvedStarters`: when all 11 saved starters are healthy, unbanned, and `ConditionPct >= 80`, all 11 `StarterUids` match `savedState` verbatim (`PreservedCount == 11, SwappedCount == 0`).
- `Resolve_ReplacesInjuredSuspendedAndFatiguedStartersObjectively`: when Slot 0 (GK) is suspended, Slot 5 is injured (`IsInjured == true`), and Slot 9 has `ConditionPct == 68`, replaces only those 3 slots with the highest-`EvaluateDualSlot` fit backups while preserving the other 8 evolved starters.
- `Resolve_MultiAbsenceCascade_NeverDuplicatesPlayer_AndKeepsGkInSlot0` *(Review Focus #4)*: when starter + primary backup are both injured and the best remaining player at Slot 4 is already locked into Slot 7, returns 11 distinct `PersonUid`s and keeps a fit GK in Slot 0 (or degrades safely if zero fit GKs exist).
- `Resolve_MismatchedTeamUid_ReturnsInvalid_AndMissingSoldStarterIsReplaced` *(Review Focus #5)*: returns `Valid == false` when `savedState.TeamUid != liveSquad.FirstTeamUid`; when `TeamUid` matches but a saved starter `PersonUid` is absent from `liveSquad` (sold/loaned out), replaces that slot cleanly with the best available player.
- `Store_RoundTripsStateAndSnapshotJson`: `SaveState`/`LoadState` and `SaveSnapshot`/`LoadSnapshot` round-trip all fields losslessly via `System.Text.Json`.
- `ReportFormatter_OutputsBilingualChineseDetailsAndYouthTags`: formatted report contains Chinese section headers, IP/OOP formation names, `[U18]`/`[U21]` youth tag, all 11 starters, Mentality/TIs, and recruitment gaps.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj --filter MatchdayAndStoreTests`
Expected: FAIL (missing classes).

- [ ] **Step 3: Implement `MatchdayLineupResolver.cs`, `TacticReportFormatter.cs`, and `EvolvedTacticStore.cs`**

- In `MatchdayLineupResolver.cs`: validate `savedState.TeamUid == liveSquad.FirstTeamUid`; deduplicate `liveSquad.Players` (filter by `includeYouthAndReserves`, excluding loaned-out/trialists/ineligible); first lock every saved starter who exists in the pool and is match-fit (`!IsInjured && !IsSuspended && !IsHeavyFatigue && ConditionPct >= minConditionPct`); then fill remaining open slots in order (Slot 0 GK first using GKs only if any fit GK exists, then outfield slots) choosing the unassigned fit player maximizing `PlayerEvaluator.EvaluateDualSlot`, with safe degradation to least-impaired unassigned player if the club has `< 11` fully fit players.
- In `TacticReportFormatter.cs` and `EvolvedTacticStore.cs`: implement clean UTF-8 bilingual report formatting and `System.Text.Json` persistence (note: use `JsonSerializerOptions` compatible with BepInEx's .NET runtime).

- [ ] **Step 4: Run full offline test suite + verify `build.ps1` compiles cleanly**

Run: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj ; powershell -ExecutionPolicy Bypass -File d:\gemini\mods\fm27\FM27Assistant\build.ps1`
Expected: ALL offline tests PASS and `FM27Assistant.dll` builds & deploys with 0 errors.

---

### Task 7: Stage 0 Live FM27 Wire-Protocol Capture & Verification Gate

**Files:**
- Modify: `Plugin.cs:200-260` (expand `DumpLiveState` filter tags for `"squad"` and `"tactic"`)
- Modify: `OverlayUI.cs:480-520` (add `"Dump: Squad/Tactic"` convenience button in Spy tab)
- Modify: `TacticCore/FormationCatalog.cs` (reconcile any canonical `0..10` slot ordering discovered from live FM27 data)

**Interfaces:**
- Consumes: Existing `Plugin.ToggleRecording`, `Plugin.DumpLiveState`, `InteropHooks`.
- Produces: Verified wire-protocol reference constants & payloads recorded into `FMProtocol.cs` in Tasks 8–9 (exact PropertyIDs for club sub-teams, team squad list, player attributes/positions/feet/injury/suspension/condition/status, tactic IP/OOP formation change, slot role change, `EventFmxRevertPlayerInstructions`, `EventFmxSetTacticTeamInstruction`, `EventFmxSetTacticSlot`, `EventFmxTeamSelectionPickPlayer`, `EventFmxQuickPickUnpickedOnly`).

- [ ] **Step 1: Add `"tactic"` / `"squad"` dump filter in `Plugin.cs` and Spy tab button in `OverlayUI.cs`, then build & deploy**

Add `squad`, `player`, `attribute`, `position`, `tactic`, `formation`, `role`, `instruction`, `mental`, `team`, `club`, `fitness`, `injury` to `Plugin.DumpLiveState`, add a `"Dump: Squad/Tactic"` button in `DrawSpyTab`, and run `build.ps1`.

- [ ] **Step 2: Run guided ~5-minute live FM27 spy capture with the user**

Ask the user to open FM27 on their Merthyr Town save and perform this exact short sequence while `Deep Record (F8)` is ON:
1. Open **First Team Squad** -> click `Dump: Squad/Tactic`, open **1 player profile** (Attributes + Positions visible) -> click `Dump: Squad/Tactic`.
2. Open **Dev Centre / U21 / U18** squad screen -> click `Dump: Squad/Tactic`.
3. Open **Tactics** screen -> click `Dump: Squad/Tactic` -> change **IP Formation** once -> change **OOP Formation** once -> change **1 IP Role** -> change **1 OOP Role** -> change **Mentality** + **2 Team Instructions** (1 In-Possession, 1 Out-of-Possession) -> click **Revert/Clear Player Instructions** (if any) -> pick **1 Player into a slot** -> switch/check **Tactic Slot 2** -> stop recording (`F8`).

- [ ] **Step 3: Parse captured `spy_log_v4.txt` and `live_dump_*.txt` & verify canonical slot ordering**

Extract every exact `InteropReference` key, `PropertyID`, and `EventFmx*` payload schema from the logs. Cross-check FM27's live `0..10` slot order on the Tactics screen against `FormationCatalog.cs` and reconcile any slot index differences + re-run `dotnet test` to keep all offline tests green.

---

### Task 8: Club-Wide Async `SquadReader` & Real-Squad Offline Verification

**Files:**
- Modify: `FMProtocol.cs` (add verified `ClubReference`, `TeamReference`, and squad/player PropertyID constants from Task 7)
- Create: `SquadReader.cs`
- Test: `tests/TacticCore.Tests/RealSquadVerificationTests.cs` (optional fixture test on captured `squad_snapshot.json`)

**Interfaces:**
- Consumes: `BindChannelClient` (`OpenPinned`, `ReadProp`, `Delay`), `FMProtocol`, `SquadSnapshot` / `SquadPlayer` / `PlayerAttributes` from `TacticCore/TacticModels.cs`, `EvolvedTacticStore.SaveSnapshot`.
- Produces:
  - `internal static class SquadReader`
  - `public static bool IsBusy { get; }`
  - `public static string Status { get; }`
  - `public static void CaptureClubSquad(bool includeYouthAndReserves, Action<SquadSnapshot, string> onDone)` — Reads `CurrentClubUid` sub-teams (First Team + U21/U18 when enabled), deduplicates `PersonUid`s *(Review Focus #1)*, batches `BindChannelClient.ReadProp` reads (throttled to avoid channel flooding, e.g., 4–6 players in flight at once), saves `Plugin.LogDir\squad_snapshot.json`, and invokes `onDone(snapshot, null)` on the Unity main thread (or `onDone(null, errorMessage)` on failure).
  - `public static void CaptureMatchdayAvailability(SquadSnapshot cachedOrNull, bool includeYouthAndReserves, Action<SquadSnapshot, string> onDone)` — Fast lightweight refresh reading only live `IsInjured`, `InjuryDaysRemaining`, `IsSuspended`, `ConditionPct`, `IsHeavyFatigue`, and current roster presence for matchday Spacebar skip (`< 0.5s`).

- [ ] **Step 1: Add verified Stage 0 squad/player protocol helpers to `FMProtocol.cs`**

Add `BuildClubRef`, `BuildTeamRef`, and exact verified PropertyID/RefType constants discovered in Task 7.

- [ ] **Step 2: Implement `SquadReader.cs`**

Implement batched async `BindChannelClient` state machine that:
- Resolves First Team (`Plugin.CurrentTeamUid`) and, when `includeYouthAndReserves` is true, enumerates reserve/U21/U18 sub-teams under `Plugin.CurrentClubUid`, tagging each player with `SquadTier.FirstTeam` / `ReserveOrU21` / `YouthU18` (keeping `FirstTeam` when a `PersonUid` appears in multiple teams).
- Reads each player's 36 outfield + 13 GK attributes, 24 positional naturalness ratings, left/right foot ratings, name, age, injury/suspension/condition/fatigue, and loan/trial/transfer-list flags.
- Emits progress updates to `SquadReader.Status` (e.g., `"Reading squad: 18/34 players..."`) and writes `Plugin.LogDir\squad_snapshot.json`.
- Also implements fast `CaptureMatchdayAvailability` for `MatchSkipManager` (reusing cached attribute ratings when the player is already known and fetching only live availability/condition properties, falling back to full read if cache is empty).

- [ ] **Step 3: Build, deploy, and live-test `SquadReader` on Merthyr Town save**

Run `build.ps1`, trigger a live squad capture in FM27, inspect `D:\Documents\Sports Interactive\Football Manager 27\FM27Assistant\logs\squad_snapshot.json`, cross-check 3 real players' attributes/positions/youth tags against their in-game profiles, and run `TacticEvolver.Evolve` against that real `squad_snapshot.json` in `.NET 8` to verify real-world evolved output and `< 500 ms` latency!

---

### Task 9: Clean-Slate `TacticWriter` & `TacticManager` Orchestration

**Files:**
- Modify: `FMProtocol.cs` (add verified Stage 0 tactic event payload builders)
- Create: `TacticWriter.cs`
- Create: `TacticManager.cs`

**Interfaces:**
- Consumes: `BindChannelClient`, `FMProtocol`, `SquadReader`, `TacticEvolver`, `MatchdayLineupResolver`, `TacticReportFormatter`, `EvolvedTacticStore`, `MatchSkipManager.ObserveTacticRef`.
- Produces:
  - `internal static class TacticWriter`
    - `public static bool IsBusy { get; }`
    - `public static string Status { get; }`
    - `public static void ApplyEvolvedTactic(EvolvedTactic tactic, SquadSnapshot snapshot, int targetSlot, bool includeYouthAndReserves, bool pickStartingXi, Action<bool, string> onDone)`
    - `public static void ApplyMatchdayLineupOnly(TacticReference tacticRef, int[] starterUids, Action<bool, string> onDone)` — Clears conflicting starter slots, sends `EventFmxTeamSelectionPickPlayer` for the 11 resolved starters, and calls `EventFmxQuickPickUnpickedOnly` to populate legal substitutes.
  - `internal static class TacticManager`
    - `public static bool AllowAsymmetric`, `IncludeYouthAndReserves`, `PickXiOnApply`, `PreserveEvolvedXiOnSkip`
    - `public static int TargetTacticSlot` (`1..3`, default `1`)
    - `public static bool IsBusy`, `string Status`
    - `public static EvolutionResult LastResult`, `SquadSnapshot LastSnapshot`, `int SelectedCandidateIndex` (`0..2`)
    - `public static EvolvedTacticState ActiveSavedState`
    - `public static void LoadConfig()`, `SaveConfig()`, `LoadSavedPlan()`
    - `public static void StartEvolve(bool reRollSeed = false)`
    - `public static void ApplySelectedCandidate()`
    - `public static void ExportFullReport()`
    - `public static void Tick(float now)` (marshals completed background `Task<EvolutionResult>` back onto Unity main thread cleanly)

- [ ] **Step 1: Add verified Stage 0 tactic write payload builders to `FMProtocol.cs`**

Add exact builders for IP/OOP `EventFmxChangeFormation`, `EventFmxSelectRole` / `EventFmxTacticQuickChangeRole`, `EventFmxRevertPlayerInstructions`, `EventFmxSetTacticTeamInstruction` (Mentality + 16 evolved + neutral `*None` resets), `EventFmxSetTacticSlot`, `EventFmxTeamSelectionPickPlayer`, and `EventFmxQuickPickUnpickedOnly`.

- [ ] **Step 2: Implement `TacticWriter.cs`**

Implement throttled sequential step queue using `BindChannelClient.Delay`:
1. Guard: abort cleanly if `Plugin.LiveInterop == null`, `Plugin.CurrentTeamUid <= 0`, or target slot uninitialized (auto-creating Slot 2/3 only if Stage 0 verified a clean 1-event creation call; else abort with clear status).
2. Activate target slot (`EventFmxSetTacticSlot`) & sync `MatchSkipManager.ObserveTacticRef(tacticRef)`.
3. Clear pre-existing custom PIs (`EventFmxRevertPlayerInstructions`).
4. Set IP formation (`EventFmxChangeFormation`, IP phase), pause ~0.20s, set OOP formation (`EventFmxChangeFormation`, OOP phase), pause ~0.25s.
5. Set all 11 IP roles and all 11 OOP roles (throttled in small batches per 0.08s so `game_plugin.dll` commits every slot).
6. Reset all `TacticEvolver.NeutralResetTiAxes` to their `*None` option, then write `Mentality` + all 16 `TacticEvolver.EvolvedTiAxes`.
7. If `pickStartingXi`: resolve live fit starters via `MatchdayLineupResolver.Resolve` (so any `<= 28d` knocked starter gets a live fit stand-in while the healthy evolved starter is preserved in `evolved_tactic_state.json`), pick the 11 starters via `EventFmxTeamSelectionPickPlayer`, then send `EventFmxQuickPickUnpickedOnly` to fill the bench.
8. Expose `ApplyMatchdayLineupOnly` for `MatchSkipManager` to reuse the exact same step-7 lineup dispatcher.

- [ ] **Step 3: Implement `TacticManager.cs`**

Wire `LoadConfig`/`SaveConfig` (`DataDir\tactic_config.txt`), `LoadSavedPlan`/`SavePlan` (`DataDir\evolved_tactic_state.json`), `StartEvolve` (`SquadReader.CaptureClubSquad` -> `Task.Run(() => TacticEvolver.Evolve(snap, opts))` -> `Tick` completion polling), `ApplySelectedCandidate` (`TacticWriter.ApplyEvolvedTactic` -> save `EvolvedTacticState` on success), and `ExportFullReport` (`TacticReportFormatter.FormatReport` -> `LogDir\tactic_report.txt`).

- [ ] **Step 4: Build & verify clean compilation**

Run: `powershell -ExecutionPolicy Bypass -File d:\gemini\mods\fm27\FM27Assistant\build.ps1`
Expected: 0 warnings/errors.

---

### Task 10: `Module D` XI Protection, 6-Tab `OverlayUI`, In-Game Verification & GitHub Sync

**Files:**
- Modify: `MatchSkipManager.cs:20-260`
- Modify: `OverlayUI.cs:40-523`
- Modify: `Plugin.cs:20-90`
- Modify: `README.md`

**Interfaces:**
- Consumes: `TacticManager`, `SquadReader.CaptureMatchdayAvailability`, `MatchdayLineupResolver.Resolve`, `TacticWriter.ApplyMatchdayLineupOnly`.
- Produces:
  - `FM27Assistant v0.6.0` with 6-tab overlay (`1.Train | 2.Team | 3.Loan | 4.Match | 5.Tactic | 6.Dev`), Spacebar Evolved-XI Protection in `MatchSkipManager`, and updated documentation synced to GitHub.

- [ ] **Step 1: Upgrade `MatchSkipManager.cs` with Evolved-XI Protection**

In `MatchSkipManager.TriggerInstantResultSkip`:
- When `AutoQuickPickEnabled` is ON, check if `TacticManager.PreserveEvolvedXiOnSkip && TacticManager.ActiveSavedState != null && TacticManager.ActiveSavedState.TeamUid == Plugin.CurrentTeamUid` *(Review Focus #5)*.
- If so: call `SquadReader.CaptureMatchdayAvailability(TacticManager.LastSnapshot, TacticManager.IncludeYouthAndReserves, ...)`, resolve the 11 fit starters with `MatchdayLineupResolver.Resolve(...)`, apply them + bench via `TacticWriter.ApplyMatchdayLineupOnly(...)`, and upon completion invoke `dispatchInstantResult()` (with a safety fallback to standard `EventFmxQuickPick(true)` if the availability read or resolution fails/times out!).
- Otherwise (new club before evolving, or toggle OFF): run existing `EventFmxQuickPick(true)` unchanged.

- [ ] **Step 2: Upgrade `OverlayUI.cs` (6-Tab Bar + `5.Tactic` Tab) and `Plugin.cs` (`v0.6.0`)**

- In `Plugin.cs`: bump `PluginVersion = "0.6.0"`, call `TacticManager.LoadConfig()` and `TacticManager.LoadSavedPlan()` in `Load()`.
- In `OverlayUI.cs`:
  - Widen `_winRect` to `new Rect(24, 90, 475, 525)`.
  - Call `TacticManager.Tick(now)` inside `Update()`.
  - Update tab bar to 6 tabs: `1.Train`, `2.Team`, `3.Loan`, `4.Match`, `5.Tactic`, `6.Dev`.
  - Add `[ON] Protect Evolved XI on Skip` toggle to `DrawMatchSkipTab` (synced with `TacticManager.PreserveEvolvedXiOnSkip`).
  - Implement `DrawTacticTab` with pure IMGUI + Win32 mouse bridge (concise ASCII/English labels): Row 1 (`Allow Asymmetric` / `Include Youth U21/U18`), Row 2 (`Protect XI on Skip` / `Slot: 1..3` cycle), `EVOLVE BEST TACTICS` + `Re-Roll`, `#1/#2/#3` candidate tabs, summary box (IP/OOP formation, Stars, Youth count, AvgFit%, Mentality, 2 lines of TIs, Benched Star / Recruitment Gap note), and `APPLY TO SLOT X` + `Export Report`.

- [ ] **Step 3: Build, deploy & run full offline + live FM27 end-to-end verification**

1. Run offline test suite: `dotnet test d:\gemini\mods\fm27\FM27Assistant\tests\TacticCore.Tests\TacticCore.Tests.csproj` -> ALL PASS.
2. Run `powershell -ExecutionPolicy Bypass -File d:\gemini\mods\fm27\FM27Assistant\build.ps1` -> 0 errors, deployed to `BepInEx\plugins\FM27Assistant\FM27Assistant.dll`.
3. In FM27 live session with the user:
   - Click `5.Tactic` -> `EVOLVE BEST TACTICS` -> verify Top 3 candidates appear cleanly in `< 1s` without UI stutter.
   - Click `Export Report` -> inspect `logs\tactic_report.txt` (verify UTF-8 Chinese/English readability and accuracy).
   - Click `APPLY TO SLOT 1` -> verify IP formation, OOP formation, 11 IP & OOP roles, Mentality, 16 TIs, clean PI reset, and Starting XI + bench appear accurately in FM27's Tactics screen with zero popups/errors.
   - Press Spacebar on Pre-Match screen -> verify `Module D` preserves evolved XI (and patches any injured/tired starter objectively) and completes Instant Result with `-1` No Match Plan.
   - Verify `BepInEx\LogOutput.log` has zero unhandled exceptions.

- [ ] **Step 4: Update `README.md` and sync source-only to GitHub (`April142521/FM27Assistant`)**

Update `README.md` for v0.6.0 (Module E + Module D XI protection + offline test instructions). Push all source files, docs, and tests to `April142521/FM27Assistant` (`main` branch, source-only, NO Releases) and verify remote HEAD commit via `gh api`.
