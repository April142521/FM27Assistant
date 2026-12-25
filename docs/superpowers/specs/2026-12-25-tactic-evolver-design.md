# FM27Assistant — Free Evolutionary Dual-Phase Tactic Synthesizer (v0.6.0) Design Spec

**Date:** 2026-12-25  
**Project:** `FM27Assistant` (`d:\gemini\mods\fm27\FM27Assistant`)  
**Target Game:** Football Manager 27 (Unity 6000.3 IL2CPP, BepInEx 6, official `GameInteropSubsystem` / `SI.Bindable.Bindings`)

---

## 1. Intent & Why

The user plays FM27 in a full-delegation ("全托管") style — delegating training (Module B), staff (Module A), loans (Module C), and skipping matches via Spacebar Instant Result with "Do Not Use Match Plan" (Module D) — and frequently switches clubs across tiers (semi-pro lower leagues up to elite clubs).

When taking over an existing or AI-built squad (or several seasons into a save when youth intakes produce elite wonderkids), fixed tactical templates routinely force top players onto the bench because the squad's positional makeup is uneven (e.g., 3 strong AMCs and no wingers, or 3 elite center-backs with attacking wing-backs). Furthermore, FM27's built-in Assistant Quick Pick on matchday can silently undo carefully crafted lineups based on biased star ratings.

**User-stated core goal:**  
> Ensure the team's strongest players get on the pitch without sitting on the bench, while winning matches as much as possible.

This module adds a **Free Evolutionary Dual-Phase Tactic Synthesizer** directly inside `FM27Assistant`: it scans the club's First Team plus Reserve/Youth squads (U21/U18), freely evolves dual-phase **In-Possession (IP) + Out-of-Possession (OOP)** tactics without locking into rigid manager presets, surfaces the Top 3 candidates with transparent scoring and squad-gap diagnostics, writes the chosen tactic cleanly into FM27's tactic board with one click, and integrates with Module D (`MatchSkipManager`) so Spacebar Auto-Skip preserves the evolved strongest XI and handles matchday injuries/suspensions/fatigue objectively.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
1. **Objective Club-Wide Squad Read**: Read the current club's First Team **and** Reserve/Youth sub-teams (U23/U21/B-team/U18 under `CurrentClubUid`, deduplicated by `PersonUid`) via FM27's official `Bindings` layer (all 36 outfield + 13 GK attributes, 24 positional naturalness ratings, left/right foot ratings, injury duration, suspension, fitness/condition, loan/transfer status) without memory-offset hacking or relying on biased coach star ratings.
2. **True Free Dual-Phase Evolution**: Search across FM27's full **63 active native formations** (`FM.UI.Formation`) for both IP and OOP phases using FM27's canonical slot-index pairing, **50 IP roles** (`FM.UI.InPossessionRole`), **39 OOP roles** (`FM.UI.OutOfPossessionRole`), **Mentality** (`FM.UI.TacticMentalities`), and **16 high-impact Team Instruction axes** (`FM.UI.TacticTeamInstructions` / `TacticTeamInstructionOptions`).
3. **Strongest-XI + Win-Rate Optimization**: Jointly optimize (a) putting the club's objectively strongest players (including youth wonderkids) on the pitch in high-efficiency positions/roles via the Hungarian algorithm and star-benching penalties, and (b) FM27 match-engine winning structure (defensive floor, valid IP↔OOP transitions, 5-lane spacing, rest defense, role synergy, and squad-matched team instructions).
4. **Top 3 Preview & Diagnostics**: Present 3 genuinely distinct evolved candidates in a new `5.Tactic` overlay tab (`Dev` shifts to `6.Dev`) plus a full UTF-8 Chinese/English report exported to `logs/tactic_report.txt` showing the XI (tagging promoted youth e.g. `[U21]` / `[U18]`), dual roles, team instructions, any benched high-rated players with reasons, and top squad recruitment gaps.
5. **Clean-Slate One-Click Game Write-Back**: Reset pre-existing custom Player Instructions (`EventFmxRevertPlayerInstructions`) and non-evolved Team Instructions to neutral defaults, then write IP formation, OOP formation, 11 IP roles, 11 OOP roles, Mentality, 16 evolved Team Instructions, activate the target slot, and pick the evolved Starting XI + bench.
6. **Module D Matchday XI Protection**: Persist the applied evolved XI & role plan to disk (`evolved_tactic_state.json`) and upgrade `MatchSkipManager` so Spacebar Auto-Skip preserves healthy evolved starters and replaces only injured, suspended, or exhausted starters using our objective `PlayerEvaluator`, rather than letting FM27's Assistant Quick Pick overwrite stars.

### Non-Goals
- **No silent tactic auto-overwriting**: Tactic evolution and write-back are always explicitly triggered by the user. (Only matchday injury/suspension/fatigue substitution runs automatically during Spacebar skip when opted in.)
- **No set-pieces, penalties, opposition instructions, or custom per-player instructions (PIs)** in v0.6.0 (pre-existing custom PIs are cleared to clean role defaults).
- **No unconstrained 24-tile custom formation dragging or custom slot relinking** outside FM27's 63 native formations and canonical slot-index pairings (rejected Route B).
- **No fog-of-war bypass on rival clubs** or native C++ `game_plugin.dll` binary patching.

### Anti-Goals (Failure Modes to Prevent)
- **Paper-green suicidal tactics**: Never output a 99%-green-circle formation with 2 defenders, zero rest defense, 3 overlapping playmakers, or an ultra-high defensive line with slow center-backs that collapses in FM27's match engine.
- **Dirty hybrid tactics after club switch**: Never leave a predecessor's conflicting Team Instructions (e.g., `DropOff` paired with evolved `Higher Defensive Line`) or hidden custom PIs active after clicking Apply.
- **Unnecessary star benching**: Never bench a top healthy star (including an elite U18/U21 wonderkid) because the search only checked 3 popular formations instead of exploring asymmetric, 3-back, diamond, or strikerless dual-phase shapes, or because AssMan Quick Pick overwrote the lineup on matchday.
- **Injury panic**: Never rebuild a season tactic around a short-term knock (`<= 28 days`) or 1-match suspension.
- **Illegal IP↔OOP mismatch or rejection**: Never pair slots differently from FM27's canonical slot-index mapping or send role/formation combinations FM27 rejects.
- **Main-thread freeze**: Never stall FM27's Unity frame loop during evolution; run search asynchronously and finish in `< 1s`.

---

## 3. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| :--- | :--- | :--- | :--- |
| **Route A: 63×63 Native Dual-Phase Free Evolution + One-Click Write-Back** | Freely pair FM27's 63 active native formations (IP × OOP, including asymmetric, strikerless, 3-back, 3-2-5, etc.) using canonical slot pairing + Hungarian optimal XI assignment + evolutionary search over IP/OOP roles and 16 TIs + clean-slate write-back & Module D XI protection. | 100% legal in FM27 (no tile-drag rejection), huge expressive freedom for uneven squads, complete closed-loop full-delegation experience. Requires one ~5 min live spy capture for squad-read & tactic-write wire protocol. | **Selected by user** |
| **Route B: Unconstrained 24-Tile Free Grid Evolution** | Mutate arbitrary 10-outfield tile coordinates in both IP and OOP outside the 63 native formations and drag slots individually. | Maximum theoretical freedom, but FM27 enforces native IP↔OOP single-player transition limits and tile dragging frequently triggers engine rejections/re-snapping; heavy anti-collision engineering cost. | Rejected (too fragile & over-complex) |
| **Route C: Evolution Brain + Text Sheet Only (Deferred Write-Back)** | Same engine as Route A, but v1 only displays/exports the tactic sheet for manual entry; write-back deferred to v2. | Faster initial prototype, lower write-protocol effort upfront, but forces ~1 min manual clicking every club switch/window and breaks the user's automated workflow. | Rejected (user wants full closed loop) |

---

## 4. Confirmed Decisions & Designer's Calls

### User-Confirmed Decisions
1. **Core Objective**: Maximize strongest players on pitch (never bench stars unnecessarily) + maximize match win rate.
2. **Module D Integration (`1A`)**: Upgrade `MatchSkipManager` so Spacebar Auto-Skip preserves our evolved XI and only swaps out injured, suspended, or severely fatigued starters using our objective `PlayerEvaluator` (instead of letting FM27's Assistant Quick Pick overwrite stars).
3. **Club-Wide Youth/Reserve Scanning (`2B`)**: Scan First Team **plus** Reserve/U23/U21/U18 sub-teams under `CurrentClubUid` so hidden academy wonderkids who already beat first-team alternatives are automatically surfaced and included in the evolved XI (clearly tagged `[U21]` / `[U18]` in UI and report; with a `[ON] Include Youth/Reserves` toggle defaulted ON).
4. **Defense Floor Over Forced Stuffing**: Hard OOP defensive rules take priority over suicidal 2-defender formations; any omitted star and the exact recruitment gap are explicitly reported.
5. **Asymmetric & Non-Mainstream Shapes Allowed by Default**: Asymmetric, 3-back, and strikerless native formations are eligible by default whenever they improve the joint score (with a `[ON] Allow Asymmetric` toggle defaulted ON).
6. **Manual Trigger + Top 3 Preview + Explicit Apply**: Never silently overwrite the tactic; show Top 3 distinct evolved options and apply only when clicked.

### Designer's Calls (Settled Technical Conventions — Please Check!)
1. **Canonical Native Slot Mapping Only**: `FormationCatalog` encodes FM27's exact native `0..10` slot-index ordering per formation (verified in Stage 0) and evaluates the single canonical `Slot i IP <-> Slot i OOP` mapping produced by `EventFmxChangeFormation`. No slot-swap relinking hacks -> guaranteed 100% alignment between evolver and in-game pitch.
2. **Clean-Slate Write-Back + 16 High-Impact TIs**: Every `APPLY` clears pre-existing custom PIs (`EventFmxRevertPlayerInstructions`), resets all non-evolved TIs to `*None`, and writes Mentality + all 16 evolved high-impact TI axes (avoiding dirty hybrid tactics after club switches).
3. **Eligibility Thresholds & Fallback Priority**:
   - **Single injury cutoff (`28 days`)**: Ignore short-term knocks/suspensions `<= 28 days` for season-tactic evolution; exclude `> 28 days` long-term injuries from the primary pool.
   - **Included**: Contracted First Team + Reserve/Youth players + incoming **loaned-in** players.
   - **Excluded**: **Loaned-out** players, **trialists**, players with agreed future departures, transfer-listed players, and unregistered/work-permit-ineligible players (where exposed by FM27 bindings).
   - **Deterministic fallback** if eligible pool `< 14` outfielders or `< 1` GK: (1) include transfer-listed players, (2) include `> 28d` injured players sorted by shortest remaining recovery, (3) include any remaining club-contracted players.
4. **Custom Attribute Scorer Authoritative & FM27 Dual-Phase Role Model**: Our pure-C# attribute-weight model + FM27 Match-Engine Physical/Mental Baseline is authoritative (native FM27 role ratings, if exposed, are logged diagnostically only). Roles are modeled as `(InPossessionRole, OutOfPossessionRole)` without legacy duties; if Stage 0 reveals active selectable duty flags on any role, the builder extends the role tuple accordingly.
5. **Target Tactic Slot (`1 / 2 / 3`) Behavior**: Defaults to `Slot 1` (always exists). Applying to Slot X also activates Slot X (`EventFmxSetTacticSlot`) and syncs `MatchSkipManager.LatestTacticRef`. If Slot 2 or 3 is uninitialized, auto-create it if Stage 0 confirms a clean 1-event flow; otherwise abort cleanly with a status prompt (`"Slot X empty — create in Tactics or apply to Slot 1"`).
6. **Live Apply vs. Season Plan for Temporarily Unavailable Starters**: Clicking `APPLY` saves the true healthy evolved XI into `evolved_tactic_state.json`, while immediately placing the best currently fit/unbanned backup into the live matchday pitch for any starter with a `<= 28d` knock/suspension, and filling bench slots via `EventFmxQuickPickUnpickedOnly` (so matchday rules & backup GK are always valid).
7. **IMGUI Font & Portability**: Keep IMGUI overlay strings concise ASCII/English (consistent with Tabs 1–4, avoiding missing CJK glyphs in Unity's default IMGUI font), while writing `logs/tactic_report.txt` in full UTF-8 Chinese + English. Keep all data portable under `Plugin.DataDir`.

---

## 5. System Architecture

To keep the evolutionary engine fast, deterministic, and testable offline without booting FM27, the module is split into **three cleanly decoupled layers**:

```
┌─────────────────────────────────────────────────────────────────────────┐
│  FM27 Live Runtime (Unity Main Thread)                                  │
│  ┌─────────────────────┐        ┌────────────────────────────────────┐  │
│  │ SquadReader         │        │ TacticWriter + MatchSkipManager    │  │
│  │ (Club Teams ->      │        │ (Clean-slate apply, Activate Slot, │  │
│  │  1st + U21/U18)     │        │  Matchday Evolved-XI Protection)   │  │
│  └──────────┬──────────┘        └─────────────────▲──────────────────┘  │
│             │ SquadSnapshot (pure DTO)            │ EvolvedTactic DTO   │
└─────────────┼─────────────────────────────────────┼─────────────────────┘
              ▼                                     │
┌─────────────────────────────────────────────────────────────────────────┐
│  Pure Managed C# Evolutionary Core (Zero Unity/IL2CPP dependencies)     │
│  • FormationCatalog (63 native IP/OOP formations + canonical 0..10 map) │
│  • PlayerEvaluator (36+13 attrs, 24 pos familiarity, foot, 89 roles)    │
│  • HungarianSolver (exact O(N^3) maximum-weight XI assignment)          │
│  • TacticEvolver (Screen 63x63 -> Memetic GA roles+16 TIs -> Top 3)     │
│  • MatchdayLineupResolver (patches injured/banned/tired slots for D)    │
│  • Offline .NET 8 Unit & Benchmark Test Harness (real + synthetic data) │
└─────────────────────────────────────────────────────────────────────────┘
              ▲
              │ Async Task.Run + poll completion in OverlayUI.Update()
┌─────────────┴───────────────────────────────────────────────────────────┐
│  OverlayUI — New "5.Tactic" Tab (6-tab bar; "6.Dev" shifted right)      │
│  Persisted state: tactic_config.txt, evolved_tactic_state.json          │
└─────────────────────────────────────────────────────────────────────────┘
```

### 5.1 Mandatory Stage 0: Live Protocol Verification Gate
Before implementing `SquadReader`, `TacticWriter`, and the `MatchSkipManager` hook against live channels, run one guided ~5-minute in-game recording session (`F8` deep record + `F10` live dump) on FM27's **Squad / Dev Centre (U21/U18)** and **Tactics** screens to lock exact PropertyIDs & payload schemas for:
1. **Club Sub-Team Enumeration**: `club` (`CurrentClubUid`) -> list of club teams (First Team, U21/Reserves, U18) -> per-team squad `PersonReference` lists.
2. **Player Data**: 36 outfield + 13 GK attributes, 24 positional naturalness values, left/right foot ratings, display name, injury length / is-injured, is-suspended, current match fitness/condition/fatigue, loan-in / loan-out / transfer-listed / trialist / registration flags, and cross-team pick eligibility for U21/U18 players.
3. **Tactic Read/Write & Clean-Slate Reset**:
   - Active `TeamTacticReference` (slot 1/2/3), `EventFmxSetTacticSlot`, and whether creating empty Slot 2/3 is a simple 1-event call.
   - `EventFmxChangeFormation` (IP phase vs OOP phase payload) + verifying canonical `0..10` slot ordering returned by FM27 for IP and OOP.
   - `EventFmxSelectRole` / `EventFmxTacticQuickChangeRole` (IP & OOP slot index + role enum value; confirm whether any legacy duty field exists).
   - `EventFmxRevertPlayerInstructions` (clearing pre-existing custom PIs) and `EventFmxSetTacticTeamInstruction` (setting Mentality + each `TacticTeamInstructions` axis to a `TacticTeamInstructionOptions` uint ID, including `*None` reset).
   - `EventFmxTeamSelectionPickPlayer`, `EventFmxTeamSelectionClearPlayer`, and `EventFmxQuickPickUnpickedOnly` (for locking 11 starters and auto-filling the bench).

### 5.2 Player Evaluation Model (`PlayerEvaluator`)
- **Pure Attribute Score (`RoleAttrScore`, `0–100`)**:
  - Covers all 50 `InPossessionRole` and 39 `OutOfPossessionRole` values with key attributes (`weight 3.0`), preferable attributes (`weight 1.5`), and a **Match-Engine Impact Baseline** (`Acceleration`, `Pace`, `Agility`, `Anticipation`, `Decisions`, `Work Rate`, `Stamina`, `Concentration` for outfielders; `Reflexes`, `Agility`, `One on Ones`, `Handling`, `Positioning`, `Aerial Reach` for GKs).
- **Positional Familiarity Factor (`PosFactor`)**:
  - Natural (`18–20`) -> `1.00`, Accomplished (`15–17`) -> `0.95`, Competent (`12–14`) -> `0.87`, Unconvincing (`9–11`) -> `0.74`, Awkward (`5–8`) -> `0.58`, Makeshift (`1–4`) -> `0.35`, GK↔Outfield -> `0.00` (hard forbidden).
- **Footedness Modifier (`FootMod`)**:
  - Inverted/cutting-in wide roles (`InsideForward`, `InsideWinger`, `InsideWingBack`, `InsideFullBack`) reward opposite strong foot (`+2.5%`) and slightly penalize weak-opposite-only (`-2.0%`).
  - Touchline wide roles (`Winger`, `WingBack`, `FullBack`, `WideMidfielder`) reward same strong foot (`+2.0%`).
  - Two-footed players (both feet `>= 15`) get a `+1.5%` versatility bonus.
- **Effective Ability**: `Eff(p, pos, role) = RoleAttrScore(p, role) * PosFactor(p, pos) * FootMod(p, pos, role)`.
- **Intrinsic Player Rank (`BestScore(p)`)**: Best `Eff(p, pos, role)` across positions where `familiarity >= 12` (or max familiarity if none `>= 12`). Ranks outfielders `#1..#N` and GKs `#1..#M` independently across the club pool.

### 5.3 Formation Space & Canonical Dual-Phase Legality (`FormationCatalog`)
- Encodes the exact canonical `0..10` `FMPositionHelper.PositionID[11]` array for all **63 active `FM.UI.Formation`** entries on FM27's 6×5 pitch grid:
  - Row `0`: `GK`
  - Row `1`: `DL(0), DCL(1), DC(2), DCR(3), DR(4)`
  - Row `2`: `WBL(0), DML(1), DMC(2), DMR(3), WBR(4)`
  - Row `3`: `ML(0), MCL(1), MC(2), MCR(3), MR(4)`
  - Row `4`: `AML(0), AMCL(1), AMC(2), AMCR(3), AMR(4)`
  - Row `5`: `STL(1), ST(2), STR(3)`
- **Canonical Slot Legality**: Pair `(F_ip, F_oop)` is legal iff `Slot 0 == GK` on both sides and for every outfield slot `i = 1..10`, the canonical transition from `F_ip[i]` to `F_oop[i]` satisfies FM27's legal transition envelope (default `|row_ip - row_oop| <= 2`, `|col_ip - col_oop| <= 1`, Manhattan distance `<= 2`, exact envelope calibrated against FM27 in Stage 0).
- **Asymmetry Filter**: When `[OFF] Allow Asymmetric`, exclude formations with unequal left/right slot balance or `*Asymmetric*` entries.
- **Hard OOP Defensive Floor**:
  - At least `3` players in Row 1 (`D*`) OR `>= 3` CBs (`DCL/DC/DCR`) + wingbacks (`WBL/WBR`).
  - At least `2` central defenders (`DCL/DC/DCR`).
  - Both flanks covered in OOP (`>= 1` player in col `0` Rows `1–3` AND `>= 1` player in col `4` Rows `1–3`).
  - At least `1` central spine protector in Rows `2–3` (`DML/DMC/DMR/MCL/MC/MCR`).

### 5.4 Multi-Stage Evolutionary Optimizer (`TacticEvolver`)

Runs asynchronously on a background thread (`Task.Run`) with a deterministic seed (plus optional Re-Roll button), budgeted for `< 500 ms` total compute:

1. **Stage A — Exhaustive Dual-Phase Screening**:
   - Candidate pool: Top 3 eligible GKs + Top 20 eligible outfielders across First Team + Youth/Reserves (sorted by `BestScore`, with deterministic fallback if pool `< 14` outfielders or `< 1` GK).
   - Precompute each player's best IP and OOP role scores at all 24 `PositionID`s (`< 2 ms`).
   - For every legal `(F_ip, F_oop)` pair under canonical `0..10` slot pairing:
     - Solve exact **Hungarian Algorithm** (`10 × K`) maximizing `0.55 * BestIp(p, F_ip[i]) + 0.45 * BestOop(p, F_oop[i])` with `1.20x` weight on top-3 squad stars.
     - Compute `MeanWeightedStarterEff - BenchStarPenalty` + coarse structural prior.
   - Retain **Top 24 structurally diverse `(F_ip, F_oop)` seeds** (capping any single IP or OOP formation to at most 4 seeds).

2. **Stage B — Memetic Evolutionary Co-Optimization (Roles + Mentality + 16 Team Instructions)**:
   - Population: ~60 individuals seeded from the Top 24 formation pairs; ~35 generations with tournament selection, role/TI crossover, targeted mutations (swap outfielders, mutate legal IP/OOP role on a slot, nudge Mentality or a TI axis, swap in a benched star with local role repair), elitism, and greedy 1-step polish on top elites.
   - **Composite Fitness Function (`0–100`)**:
     - **45% — Strongest XI Effective Ability**: Weighted mean of `0.55 * IpEff + 0.45 * OopEff` across all 11 starters, with `1.25x` weight on top-3 club stars.
     - **15% — Star Preservation Score**: Deducts sharply for every top-10 intrinsic outfielder left on the bench, scaled by rank and `(BestScore(benched) - MinStarterBestScore)`.
     - **25% — Tactical Structure & Role Synergy (Win-Rate Core)**:
       - *Rest Defense*: Penalize `< 3` outfielders holding deep/conservative IP roles behind the ball (`CentreBack`, `BallPlayingCentreBack`, `NoNonsenseCentreBack`, `WideCentreBack`, `Anchor`, `HalfBack`, `DefensiveMidfielder`, `InsideFullBack`, `NoNonsenseFullBack`, `FullBack`).
       - *5-Lane IP Occupancy*: Reward covering `>= 4` of the 5 attacking vertical lanes (Left Wide, Left Half-Space, Central, Right Half-Space, Right Wide) and penalize `>= 3` players crowding the same zone.
       - *Creator / Finisher / Width Balance*: Reward `>= 1` reliable progression/playmaking role, `>= 2` box-attacking/finishing threats, and width presence on both flanks; penalize clashing duplicates (e.g., `>= 3` playmakers or 2 pure Poachers with 0 creators).
       - *OOP Press/Cover Synergy*: Pair aggressive pressers/stoppers (`OPPressing*`, `OPStopping*`) with covering/screening units (`OPCovering*`, `OPScreening*`, `OPHolding*`), and align GK OOP role (`OPSweeperKeeper` vs `OPLineKeeper`) with Defensive Line height.
     - **15% — Squad-to-Team-Instruction Fit & FM27 Engine Meta Alignment** (covering **Mentality** + **16 high-impact TI axes**):
       - *Defensive Block & Pressing*: `LineOfEngagement`, `DefensiveLine`, `DefensiveLineBehaviour` (`HoldLine`/`DropOff`), `PressingTrigger`, `DefensiveTransition` (`Counterpress`/`Regroup`), `Tackling`, `PreventShortGKDistribution` — driven by CB Pace/Acceleration, XI Stamina/Work Rate/Anticipation/Tackling (rewarding high-EV proactive pressing when physicals meet threshold; pulling back to Standard/Mid-Block when CBs are slow or semi-pro stamina is weak).
       - *In-Possession Tempo & Progression*: `PassingDirectness`, `Tempo`, `AttackingTransition` (`Counter`/`HoldShape`), `TeamWidth`, `CreativeFreedom`, `BuildUpStrategy` (`PlayThroughPress`/`BypassPress`), `Dribbling` — matched to XI Passing/Vision/Decisions/First Touch/Dribbling (preventing semi-pro low-technique squads from suicidal short/expressive build-up).
       - *Final Third*: `PassReception` (`IntoSpace`/`IntoFeet`), `Patience` (`WorkBallIntoBox`/`HitEarlyCrosses`), `CrossingStyle` (`LowCrosses`/`WhippedCrosses`/`FloatCrosses`) — matched to forward Jumping Reach vs Pace/Off the Ball.
       - *Mentality*: `Cautious`..`Attacking` matched to attacking vs defensive quality skew (favoring `Positive` / `Balanced` as high-EV defaults).
       - All remaining ultra-situational axes (`TimeWasting`, `PlayForSetPieces`, `GoalkeeperUpForAttackingSetPieces`, `ProgressThrough`, `SupportingRuns*`, `GoalKicks`, `GKDistribution*`, `PressingTrap`, `CrossEngagement`, `ShotsFromDistance`) are explicitly reset to `*None` on Apply.

3. **Stage C — Diverse Top 3 Selection & Diagnostics**:
   - Select Top 3 candidates requiring distinct IP or OOP formations across the 3 slots.
   - Generate diagnostics per candidate: `OverallScore`, `StarterAvgFit%`, `StarsOnPitch` (`X/10`), `YouthPromotedCount`, `WeakestStarter`, `BenchedStars` (with concise reason), and `RecruitmentGaps` (top 2 highest-value positional upgrades).

### 5.5 Module D Matchday XI Protection (`MatchdayLineupResolver` + `MatchSkipManager`)
- **Persisted Plan (`evolved_tactic_state.json`)**: Saved whenever the user clicks `APPLY TO SLOT X`, storing `ClubUid`, `TeamUid`, `TacticSlot`, `IpFormation`, `OopFormation`, and the 11 canonical slots `(SlotIndex, StarterPersonUid, IpPos, OopPos, IpRole, OopRole)`.
- **Pre-Match Spacebar Hook (`MatchSkipManager.TriggerInstantResultSkip`)**:
  - New toggle `[ON] Preserve Evolved XI on Skip` (default ON when an evolved plan exists for `CurrentTeamUid`, visible in `4.Match` and `5.Tactic`).
  - When enabled on matchday:
    1. Read live matchday status for the squad pool (Injured, Suspended, Condition/Sharpness/Fatigue; threshold: unavailable or condition `< 80%` / heavy fatigue warning — exact scale calibrated in Stage 0).
    2. For each of the 11 canonical slots: keep `StarterPersonUid` if fit & eligible; otherwise pick the highest-`Eff(p, ipPos, ipRole, oopPos, oopRole)` currently fit & eligible remaining player across the club pool (First Team + Youth/Reserves if enabled).
    3. Clear conflicts & pick the 11 resolved starters via `EventFmxTeamSelectionPickPlayer`, call `EventFmxQuickPickUnpickedOnly` to populate legal substitutes on the bench, then proceed directly to `ProcessInstantResult (-1 No Match Plan) -> ProcessConfirmTeamSelection(UsingInstantResult=true)`.
  - If no saved plan exists for the current team (e.g., right after joining a brand-new club before evolving) or if the toggle is OFF, fall back seamlessly to the existing `EventFmxQuickPick(true)` behavior.

### 5.6 Overlay UX (`5.Tactic` Tab in `OverlayUI.cs`)
- Widen `_winRect` from `445×495` to `475×525`; 6 top tabs: `1.Train | 2.Team | 3.Loan | 4.Match | 5.Tactic | 6.Dev`.
- **`5.Tactic` Controls (pure IMGUI + Win32 mouse bridge, ASCII/English labels)**:
  - Row 1 toggles: `[ON] Allow Asymmetric` | `[ON] Include Youth/U21/U18`
  - Row 2 toggles: `[ON] Protect XI on Skip` | `[Slot: 1]` (click to cycle `1 -> 2 -> 3`)
  - Primary CTA: **`EVOLVE BEST TACTICS`** (reads club squads -> runs background evolution -> displays Top 3)
  - Candidate selector: `#1 (XX.X)` | `#2 (XX.X)` | `#3 (XX.X)`
  - Compact Summary Box:
    - `IP: <Formation>  |  OOP: <Formation>`
    - `Stars: 10/10 | Youth: 1 [U18] | Fit: 84% | Mentality: Positive`
    - Key TIs (2 concise lines)
    - Benched Star / Recruitment Gap note (2 concise lines)
  - Bottom CTAs:
    - **`APPLY TO SLOT X`** (clean-slate throttled write-back + activate slot + pick XI + save `evolved_tactic_state.json`)
    - **`Export Report`** (writes full UTF-8 Chinese/English report of all 3 candidates to `logs/tactic_report.txt`)

---

## 6. Verification & Testing Strategy

1. **Offline Pure-C# Test & Benchmark Harness (`.NET 8`, excluded from `build.ps1` mod DLL)**:
   - `HungarianSolver` exactness tests against brute-force optimal assignments on random rectangular matrices.
   - `FormationCatalog` invariant checks (all 63 formations have `Slot 0 == GK` + 10 unique outfield `PositionID`s; canonical transition & OOP defensive-floor invariants hold).
   - `TacticEvolver` & `MatchdayLineupResolver` benchmark suite across **6 fixtures**:
     1. Real captured Merthyr Town (semi-pro lower league) squad JSON
     2. "4-Striker / 0-Winger" uneven squad (verify no 2-back suicidal shape, maximum stars fielded, explicit benched-star + wing gap diagnostic)
     3. "3 Elite CBs + Attacking WBs" squad (verify 3-back/5-back emergence)
     4. "Slow CBs + Low Stamina" lower-league squad (verify no suicidal Much Higher Line + Much Higher Pressing)
     5. "Hidden U18 Wonderkid" squad (verify youth gem is surfaced, tagged `[U18]`, and starts ahead of weaker senior players)
     6. Matchday injury/suspension/fatigue replacement test (verify `MatchdayLineupResolver` preserves fit evolved starters and replaces only unavailable slots objectively; full evolution runtime `< 500 ms` + deterministic).
2. **In-Game Verification in FM27**:
   - Verify `SquadReader` accurately extracts First Team + U21/U18 players, attributes, positions, and injury/fitness flags (cross-checked against in-game profiles and saved to `logs/squad_snapshot.json`).
   - Verify `TacticWriter` performs clean-slate PI/TI reset and writes IP/OOP formations, 11 IP & OOP roles, Mentality, 16 TIs, activates target slot, and picks the XI + bench with zero errors/popups.
   - Verify Module D Spacebar Auto-Skip preserves the evolved XI on healthy matchdays and objectively patches an injured/fatigued starter when needed, with zero BepInEx errors in `LogOutput.log`.

---

## 7. Left to the Builder

- Exact C# source file decomposition under `d:\gemini\mods\fm27\FM27Assistant\` (`build.ps1` auto-compiles `*.cs` recursively outside `dist/`; keep offline `.NET 8` test project in an excluded path or separate folder so `build.ps1` stays clean).
- Exact PropertyIDs, reference keys, and event payload structs confirmed during Stage 0 live spy capture.
- Exact numerical calibration of synergy weights, mutation rates, and fitness condition cutoff (validated via offline tests and live capture).
- Exact Chinese display labels for formations, roles, and team instructions in `logs/tactic_report.txt`.
