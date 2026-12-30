using System;
using System.Collections.Generic;
using System.Linq;
using FM.GamePlugin;
using FM.UI;
using FM27Assistant.TacticCore;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Clean-slate throttled writer for FM27's TeamTactic channel.
    /// Uses live TeamTacticReference context introspection + live TacticalPositionsCombined slot matching
    /// so IP/OOP roles, Mentality, 16 Team Instructions, and Starting XI land on the exact right FM27 slots.
    /// </summary>
    internal static class TacticWriter
    {
        public static bool IsBusy { get; private set; }
        public static string Status { get; private set; } = "Idle.";

        private const uint PropIdPositionRole = 1698852728u;
        private const uint PropIdSelectedTiOption = 896229995u;

        private sealed class LiveTacticSlot
        {
            public int TeamSelectionIndex;
            public FmPositionId IpPos;
            public FmPositionId OopPos;
            public uint IpMask;
            public uint OopMask;
            public int CurrentPlayerUid;
        }

        private static List<string> GetRequiredContextNames(uint propId)
        {
            var names = new List<string>();
            try
            {
                var list = new Il2CppSystem.Collections.Generic.List<ContextID>();
                TeamTacticReference.GetContextsInternal(propId, list);
                for (int i = 0; i < list.Count; i++)
                {
                    string raw = list[i].ToString();
                    int colon = raw.IndexOf(':');
                    names.Add(colon > 0 ? raw.Substring(0, colon) : raw);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[TacticWriter] GetContexts({propId}) err: {ex.Message}");
            }
            return names;
        }

        public static void ApplyEvolvedTactic(
            EvolvedTactic tactic,
            SquadSnapshot snapshot,
            int targetSlot,
            bool includeYouthAndReserves,
            bool pickStartingXi,
            Action<bool, string, EvolvedTacticState> onDone)
        {
            if (IsBusy)
            {
                onDone?.Invoke(false, "TacticWriter is already busy.", null);
                return;
            }
            if (tactic == null || tactic.Slots == null || tactic.Slots.Length < 11)
            {
                onDone?.Invoke(false, "No valid evolved tactic selected.", null);
                return;
            }
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null || Plugin.SessionGuid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                onDone?.Invoke(false, "Session not ready (open Tactics screen once).", null);
                return;
            }

            targetSlot = Math.Max(1, Math.Min(3, targetSlot));
            IsBusy = true;
            Status = $"Validating tactic slot {targetSlot}...";

            var tacticRef = FMProtocol.BuildTeamTacticRef(Plugin.SessionGuid, Plugin.CurrentTeamUid, targetSlot);

            Action proceedWithSlot = () =>
            {
                // Step 1: Activate target slot & sync MatchSkipManager
                try
                {
                    if (targetSlot >= 1)
                    {
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxSetTacticSlot,
                            tacticRef,
                            FMProtocol.DynInt(targetSlot - 1));
                    }
                    MatchSkipManager.ObserveTacticRef(tacticRef);
                }
                catch { }

                // Step 2: Revert pre-existing custom Player Instructions (clean slate)
                Status = "Clearing old custom player instructions...";
                try
                {
                    for (int s = 0; s < 11; s++)
                    {
                        var revIp = new DynamicReference();
                        revIp[FMProtocol.PropTeamSelectionIndex] = FMProtocol.DynInt(s);
                        revIp[FMProtocol.PropIsInPossession] = FMProtocol.DynBool(true);
                        Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxRevertPlayerInstructions, tacticRef, FMProtocol.DynRef(revIp));

                        var revOop = new DynamicReference();
                        revOop[FMProtocol.PropTeamSelectionIndex] = FMProtocol.DynInt(s);
                        revOop[FMProtocol.PropIsInPossession] = FMProtocol.DynBool(false);
                        Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxRevertPlayerInstructions, tacticRef, FMProtocol.DynRef(revOop));
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Logger?.LogWarning($"[TacticWriter] RevertPI err (continuing): {ex.Message}");
                }

                // Step 3: Set IP Formation then OOP Formation via verified TeamTactic::Formation (Contexts=[InPossession])
                BindChannelClient.Delay(0.15f, () =>
                {
                    Status = $"Applying IP ({tactic.IpFormation}) & OOP ({tactic.OopFormation})...";
                    WriteFormationPhase(tacticRef, tactic.IpFormation, isInPossession: true, () =>
                    {
                        BindChannelClient.Delay(0.20f, () =>
                        {
                            WriteFormationPhase(tacticRef, tactic.OopFormation, isInPossession: false, () =>
                            {
                                // Step 4: Read live TacticalPositionsCombined to get FM27's exact 0..10 slot mapping!
                                BindChannelClient.Delay(0.30f, () =>
                                {
                                    Status = "Reading live FM27 0..10 slot layout...";
                                    BindChannelClient.ReadProp(tacticRef, "TacticalPositionsCombined", tv =>
                                    {
                                        var liveSlots = ParseLiveTacticSlots(tv);
                                        Plugin.Logger?.LogInfo($"[TacticWriter] Live TacticalPositionsCombined count={liveSlots.Count}");

                                        var slotMap = MatchEvolvedToLiveSlots(tactic.Slots, liveSlots);
                                        WriteRolesAndInstructions(tacticRef, tactic, snapshot, slotMap, liveSlots, includeYouthAndReserves, pickStartingXi, onDone);
                                    }, 2.5f);
                                });
                            });
                        });
                    });
                });
            };

            if (targetSlot == 1)
            {
                proceedWithSlot();
            }
            else
            {
                string validProp = targetSlot == 2 ? "TacticSlot2Valid" : "TacticSlot3Valid";
                var slot1Ref = FMProtocol.BuildTeamTacticRef(Plugin.SessionGuid, Plugin.CurrentTeamUid, 1);
                BindChannelClient.ReadProp(slot1Ref, validProp, tv =>
                {
                    bool valid = false;
                    FMProtocol.TryExtractBool(tv, out valid);
                    if (!valid)
                    {
                        IsBusy = false;
                        string msg = $"Slot {targetSlot} empty - create it in FM27 Tactics first, or apply to Slot 1.";
                        Status = msg;
                        onDone?.Invoke(false, msg, null);
                        return;
                    }
                    proceedWithSlot();
                }, 2.0f);
            }
        }

        private static void WriteFormationPhase(TeamTacticReference tacticRef, FmFormation formation, bool isInPossession, Action onDone)
        {
            var ctx = new Dictionary<string, TypedValue> { ["InPossession"] = FMProtocol.DynBool(isInPossession) };
            BindChannelClient.WritePropWithContextDiag(tacticRef, "Formation", ctx, FMProtocol.DynInt((int)formation), diag =>
            {
                Plugin.Logger?.LogInfo($"[TacticWriter] Formation(IP={isInPossession})={formation}({(int)formation}) -> {diag}");
                // If Formation expects a DisplayValuePair DynamicReference instead of bare DynamicNumber, retry with DynamicReference
                if (diag != null && diag.Contains("DynamicReference") && !diag.Contains($"DynamicNumber({(int)formation})"))
                {
                    var dr = FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("", (int)formation));
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "Formation", ctx, dr, diag2 =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Formation(IP={isInPossession}) DynamicRef retry -> {diag2}");
                        onDone?.Invoke();
                    }, 1.8f);
                }
                else
                {
                    // Also check live FormationName for clear log proof
                    BindChannelClient.ReadPropWithContext(tacticRef, "FormationName", ctx, nameTv =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Live FormationName(IP={isInPossession}) = '{FMProtocol.TryExtractString(nameTv)}'");
                        onDone?.Invoke();
                    }, 1.0f);
                }
            }, 2.0f);
        }

        private static void WriteRolesAndInstructions(
            TeamTacticReference tacticRef,
            EvolvedTactic tactic,
            SquadSnapshot snapshot,
            int[] liveIdxForEvolvedSlot,
            List<LiveTacticSlot> liveSlots,
            bool includeYouthAndReserves,
            bool pickStartingXi,
            Action<bool, string, EvolvedTacticState> onDone)
        {
            var roleCtxNames = GetRequiredContextNames(PropIdPositionRole);
            var tiCtxNames = GetRequiredContextNames(PropIdSelectedTiOption);
            Plugin.Logger?.LogInfo($"[TacticWriter] PositionRole contexts=[{string.Join(",", roleCtxNames)}], TI contexts=[{string.Join(",", tiCtxNames)}]");

            var actions = new List<Action<Action>>();

            // 1. Write MentalityDropdown (verified live in Stage 0!)
            actions.Add(next =>
            {
                Status = $"Setting Mentality: {tactic.Instructions.Mentality}...";
                var mVal = FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("", (int)tactic.Instructions.Mentality));
                BindChannelClient.WritePropDiag(tacticRef, "MentalityDropdown", mVal, diag =>
                {
                    Plugin.Logger?.LogInfo($"[TacticWriter] MentalityDropdown ({tactic.Instructions.Mentality}) -> {diag}");
                    next();
                }, 2.0f);
            });

            // Build live-slot-ordered EvolvedTacticState up front so role fallbacks update persisted state accurately
            var liveByIdx = liveSlots.ToDictionary(x => x.TeamSelectionIndex);
            var playersByUid = snapshot != null && snapshot.Players != null
                ? snapshot.Players.GroupBy(p => p.PersonUid).ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<int, SquadPlayer>();

            var liveOrderedSlots = new EvolvedSlot[11];
            for (int s = 0; s < 11; s++)
            {
                int liveIdx = liveIdxForEvolvedSlot[s];
                if (liveIdx < 0 || liveIdx >= 11) liveIdx = s;
                var src = tactic.Slots[s];
                var ls = liveByIdx.TryGetValue(liveIdx, out var found) ? found : null;
                liveOrderedSlots[liveIdx] = new EvolvedSlot
                {
                    SlotIndex = liveIdx,
                    PlayerUid = src.PlayerUid,
                    PlayerName = src.PlayerName,
                    PlayerTier = src.PlayerTier,
                    IpPos = ls != null ? ls.IpPos : src.IpPos,
                    OopPos = ls != null ? ls.OopPos : src.OopPos,
                    IpRole = src.IpRole,
                    OopRole = src.OopRole,
                    IpEff = src.IpEff,
                    OopEff = src.OopEff,
                    CombinedEff = src.CombinedEff,
                    IpFamiliarity = src.IpFamiliarity,
                    OopFamiliarity = src.OopFamiliarity,
                    MetaAttrsTag = src.MetaAttrsTag ?? ""
                };
            }
            var liveState = new EvolvedTacticState
            {
                ClubUid = Plugin.CurrentClubUid,
                TeamUid = Plugin.CurrentTeamUid,
                TacticSlot = TacticManager.TargetTacticSlot,
                UseMetaEngine = tactic.UsedMetaEngine,
                IpFormation = tactic.IpFormation,
                OopFormation = tactic.OopFormation,
                Slots = liveOrderedSlots,
                Instructions = tactic.Instructions != null ? tactic.Instructions.Clone() : new TeamInstructionPlan(),
                SavedAtIso = System.DateTime.UtcNow.ToString("o")
            };

            // 2. Write 11 IP roles & 11 OOP roles (with best-fit ranked fallback if FM27 rejects any role with after=0)
            for (int s = 0; s < 11; s++)
            {
                var evSlot = tactic.Slots[s];
                int liveIdx = liveIdxForEvolvedSlot[s];
                var liveSlot = liveByIdx.TryGetValue(liveIdx, out var ls) ? ls : null;
                FmPositionId actualIpPos = liveSlot != null ? liveSlot.IpPos : evSlot.IpPos;
                FmPositionId actualOopPos = liveSlot != null ? liveSlot.OopPos : evSlot.OopPos;
                uint ipMask = liveSlot != null ? liveSlot.IpMask : PosIdToMask(actualIpPos);
                uint oopMask = liveSlot != null ? liveSlot.OopMask : PosIdToMask(actualOopPos);
                playersByUid.TryGetValue(evSlot.PlayerUid, out var assignedPlayer);

                var legalIp = RoleWeightCatalog.GetLegalIpRoles(actualIpPos);
                var rankedIp = legalIp
                    .OrderByDescending(r => assignedPlayer != null ? PlayerEvaluator.EvaluateIpRole(assignedPlayer, actualIpPos, r) : 0.0)
                    .ToList();
                FmIpRole safeIpRole = legalIp.Contains(evSlot.IpRole)
                    ? evSlot.IpRole
                    : (rankedIp.Count > 0 ? rankedIp[0] : FmIpRole.CentralMidfielder);

                var legalOop = RoleWeightCatalog.GetLegalOopRoles(actualOopPos);
                var rankedOop = legalOop
                    .OrderByDescending(r => assignedPlayer != null ? PlayerEvaluator.EvaluateOopRole(assignedPlayer, actualOopPos, r) : 0.0)
                    .ToList();
                FmOopRole safeOopRole = legalOop.Contains(evSlot.OopRole)
                    ? evSlot.OopRole
                    : (rankedOop.Count > 0 ? rankedOop[0] : FmOopRole.OPCentralMidfielder);

                var ipFallbacks = rankedIp.Where(r => r != safeIpRole).ToList();
                var oopFallbacks = rankedOop.Where(r => r != safeOopRole).ToList();
                FmIpRole fallbackIpRole = ipFallbacks.Count > 0 ? ipFallbacks[0] : safeIpRole;
                FmOopRole fallbackOopRole = oopFallbacks.Count > 0 ? oopFallbacks[0] : safeOopRole;

                Action<FmIpRole, FmOopRole> syncLiveSlotRole = (ipR, oopR) =>
                {
                    var slotObj = liveOrderedSlots[liveIdx];
                    if (slotObj == null) return;
                    slotObj.IpRole = ipR;
                    slotObj.OopRole = oopR;
                    if (assignedPlayer != null)
                    {
                        double ipE = PlayerEvaluator.EvaluateIpRole(assignedPlayer, actualIpPos, ipR);
                        double oopE = PlayerEvaluator.EvaluateOopRole(assignedPlayer, actualOopPos, oopR);
                        slotObj.IpEff = Math.Round(ipE, 1);
                        slotObj.OopEff = Math.Round(oopE, 1);
                        slotObj.CombinedEff = Math.Round(0.55 * ipE + 0.45 * oopE, 1);
                    }
                };
                syncLiveSlotRole(safeIpRole, safeOopRole);

                actions.Add(next =>
                {
                    Status = $"Writing IP role {actualIpPos}: {safeIpRole}...";
                    var ctx = BuildRoleContexts(roleCtxNames, liveIdx, isInPossession: true, ipMask);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)safeIpRole), diag =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} ({actualIpPos}) IP Role {safeIpRole} -> {diag}");
                        if (diag != null && diag.Contains("after=DynamicNumber(0)") && safeIpRole != fallbackIpRole)
                        {
                            BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)fallbackIpRole), diag2 =>
                            {
                                Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} IP Role fallback {fallbackIpRole} -> {diag2}");
                                syncLiveSlotRole(fallbackIpRole, liveOrderedSlots[liveIdx]?.OopRole ?? safeOopRole);
                                next();
                            }, 1.4f);
                        }
                        else next();
                    }, 1.6f);
                });

                actions.Add(next =>
                {
                    Status = $"Writing OOP role {actualOopPos}: {safeOopRole}...";
                    var ctx = BuildRoleContexts(roleCtxNames, liveIdx, isInPossession: false, oopMask);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)safeOopRole), diag =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} ({actualOopPos}) OOP Role {safeOopRole} -> {diag}");
                        if (diag != null && diag.Contains("after=DynamicNumber(0)") && safeOopRole != fallbackOopRole)
                        {
                            BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)fallbackOopRole), diag2 =>
                            {
                                Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} OOP Role fallback {fallbackOopRole} -> {diag2}");
                                syncLiveSlotRole(liveOrderedSlots[liveIdx]?.IpRole ?? safeIpRole, fallbackOopRole);
                                next();
                            }, 1.4f);
                        }
                        else next();
                    }, 1.6f);
                });
            }

            // 3. Reset non-evolved TIs to neutral *None, then write 16 evolved TIs
            foreach (var kv in TacticEvolver.NeutralResetTiAxes)
            {
                var axis = kv.Key;
                var opt = kv.Value;
                actions.Add(next =>
                {
                    var ctx = BuildTiContexts(tiCtxNames, axis);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "SelectedTeamInstructionOption", ctx, FMProtocol.DynUInt((uint)opt), _ => next(), 1.2f);
                });
            }

            foreach (var axis in TacticEvolver.EvolvedTiAxes)
            {
                var ax = axis;
                var opt = tactic.Instructions.Get(ax);
                if (opt == FmTeamInstructionOption.None) continue;
                actions.Add(next =>
                {
                    Status = $"Setting TI {ax}...";
                    var ctx = BuildTiContexts(tiCtxNames, ax);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "SelectedTeamInstructionOption", ctx, FMProtocol.DynUInt((uint)opt), diag =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] TI {ax}={opt} -> {diag}");
                        next();
                    }, 1.4f);
                });
            }

            // Execute action queue cleanly with short frame spacing
            RunQueue(actions, 0, () =>
            {
                if (!pickStartingXi)
                {
                    IsBusy = false;
                    Status = $"Applied {tactic.SummaryLine}!";
                    onDone?.Invoke(true, Status, liveState);
                    return;
                }

                // Manual tactic apply: keep all healthy evolved starters even right after a match (minConditionPct: 0);
                // only substitute genuinely injured/suspended/departed slots. Matchday 80% fatigue filter stays in MatchSkipManager.
                var resolved = snapshot != null
                    ? MatchdayLineupResolver.Resolve(liveState, snapshot, includeYouthAndReserves, minConditionPct: 0)
                    : null;

                var orderedForLiveSlots = new int[11];
                for (int liveIdx = 0; liveIdx < 11; liveIdx++)
                {
                    orderedForLiveSlots[liveIdx] = (resolved != null && resolved.Valid)
                        ? resolved.StarterUids[liveIdx]
                        : (liveOrderedSlots[liveIdx] != null ? liveOrderedSlots[liveIdx].PlayerUid : 0);
                }

                ApplyMatchdayLineupInternal(tacticRef, orderedForLiveSlots, snapshot, (ok, msg) =>
                {
                    IsBusy = false;
                    Status = ok ? $"Applied tactic + XI ({tactic.SummaryLine})!" : $"Applied tactic (XI note: {msg})";
                    onDone?.Invoke(true, Status, liveState);
                });
            });
        }

        public static void ApplyMatchdayLineupOnly(TacticReference tacticRef, int[] starterUidsByLiveSlot, Action<bool, string> onDone, SquadSnapshot snapshot = null)
        {
            if (IsBusy)
            {
                onDone?.Invoke(false, "TacticWriter is already busy.");
                return;
            }
            if (Plugin.LiveInterop == null || tacticRef == null || starterUidsByLiveSlot == null || starterUidsByLiveSlot.Length < 11)
            {
                onDone?.Invoke(false, "Invalid lineup args.");
                return;
            }

            IsBusy = true;
            ApplyMatchdayLineupInternal(tacticRef, starterUidsByLiveSlot, snapshot ?? TacticManager.LastSnapshot, (ok, msg) =>
            {
                IsBusy = false;
                onDone?.Invoke(ok, msg);
            });
        }

        private static void ApplyMatchdayLineupInternal(TacticReference tacticRef, int[] starterUidsByLiveSlot, SquadSnapshot snapshot, Action<bool, string> onDone)
        {
            if (Plugin.LiveInterop == null || tacticRef == null || starterUidsByLiveSlot == null || starterUidsByLiveSlot.Length < 11)
            {
                onDone?.Invoke(false, "Invalid lineup args.");
                return;
            }

            Status = "Applying evolved Starting XI via EventFmxSwapPlayers...";
            int guid = Plugin.SessionGuid;

            // Step 1: Read live TacticalPositionsCombined so we have exact FM27 IPPosition masks for every live slot 0..10
            BindChannelClient.ReadProp(tacticRef, "TacticalPositionsCombined", tv =>
            {
                var liveSlots = ParseLiveTacticSlots(tv);
                var maskBySlot = new Dictionary<int, uint>();
                var initialStarterUids = new HashSet<int>();
                foreach (var ls in liveSlots)
                {
                    maskBySlot[ls.TeamSelectionIndex] = ls.IpMask;
                    if (ls.CurrentPlayerUid > 0) initialStarterUids.Add(ls.CurrentPlayerUid);
                }

                // Collect non-starter spare UIDs so any starter-to-starter move (0..10 -> 0..10) can evict
                // via an off-pitch player first. Direct starter-to-starter EventFmxSwapPlayers(InPossession=true)
                // swaps IP shirts without moving OOP assignments, crossing IP/OOP positions on the pitch!
                var targetStarterSet = new HashSet<int>(starterUidsByLiveSlot.Where(u => u > 0));
                var spareUids = new List<int>();
                if (snapshot != null && snapshot.Players != null)
                {
                    foreach (var sp in snapshot.Players.OrderBy(p => p.Tier))
                    {
                        if (sp == null || sp.PersonUid <= 0 || sp.IsLoanedOut || sp.IsTrialist) continue;
                        if (targetStarterSet.Contains(sp.PersonUid) || initialStarterUids.Contains(sp.PersonUid)) continue;
                        if (!spareUids.Contains(sp.PersonUid)) spareUids.Add(sp.PersonUid);
                    }
                }
                int spareCursor = 0;

                var steps = new List<Action<Action>>();
                for (int slot = 0; slot < 11; slot++)
                {
                    int liveSlot = slot;
                    int pUid = starterUidsByLiveSlot[liveSlot];
                    if (pUid <= 0) continue;
                    uint ipMask = maskBySlot.TryGetValue(liveSlot, out uint m) && m > 0 ? m : 0u;

                    steps.Add(next =>
                    {
                        var slotCtx = new Dictionary<string, TypedValue> { ["TeamSelectionIndex"] = FMProtocol.DynInt(liveSlot) };
                        BindChannelClient.ReadPropWithContext(tacticRef, "PlayerFromTeamSelectionIndex", slotCtx, curTv =>
                        {
                            int curUid = 0;
                            var curRef = FMProtocol.TryExtractInteropRef(curTv);
                            if (curRef != null) curRef.TryGetValue(FMProtocol.KeyDref, out curUid);

                            if (curUid == pUid)
                            {
                                Plugin.Logger?.LogInfo($"[TacticWriter] PickXI Slot {liveSlot}: Person {pUid} already in place.");
                                next();
                                return;
                            }

                            var personRef = FMProtocol.BuildPersonRef(guid, pUid);
                            var personCtx = new Dictionary<string, TypedValue> { ["Person"] = FMProtocol.DynInteropRef(personRef) };
                            BindChannelClient.ReadPropWithContext(tacticRef, "TeamSelectionIndexFromPlayer", personCtx, tsTv =>
                            {
                                int srcTsIdx = -1;
                                if (FMProtocol.TryExtractInt(tsTv, out int parsedIdx))
                                    srcTsIdx = parsedIdx;

                                Action<int, bool, Action> sendAndVerify = (effectiveSrcIdx, includeNegIdx, afterCheck) =>
                                {
                                    try
                                    {
                                        var payload = FMProtocol.BuildSwapPlayerIntoSlotPayload(personRef, effectiveSrcIdx, ipMask, liveSlot, includeNegIdx);
                                        Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxSwapPlayers, tacticRef, payload);
                                    }
                                    catch (Exception ex)
                                    {
                                        Plugin.Logger?.LogWarning($"[TacticWriter] SwapPlayers slot={liveSlot} uid={pUid} err: {ex.Message}");
                                    }

                                    BindChannelClient.Delay(0.08f, () =>
                                    {
                                        BindChannelClient.ReadPropWithContext(tacticRef, "PlayerFromTeamSelectionIndex", slotCtx, verifyTv =>
                                        {
                                            int afterUid = 0;
                                            var afterRef = FMProtocol.TryExtractInteropRef(verifyTv);
                                            if (afterRef != null) afterRef.TryGetValue(FMProtocol.KeyDref, out afterUid);

                                            if (afterUid == pUid)
                                            {
                                                Plugin.Logger?.LogInfo($"[TacticWriter] PickXI Slot {liveSlot} (mask={ipMask}) <- Person {pUid} (from ts={effectiveSrcIdx}) [VERIFIED after={afterUid}]");
                                                afterCheck();
                                            }
                                            else if (effectiveSrcIdx < 0 && !includeNegIdx)
                                            {
                                                // Retry once with explicit DragDropExtraData2 = -1 for unpicked players
                                                try
                                                {
                                                    var retryPayload = FMProtocol.BuildSwapPlayerIntoSlotPayload(personRef, -1, ipMask, liveSlot, includeNegativeSourceIdx: true);
                                                    Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxSwapPlayers, tacticRef, retryPayload);
                                                }
                                                catch { }
                                                BindChannelClient.Delay(0.08f, () =>
                                                {
                                                    BindChannelClient.ReadPropWithContext(tacticRef, "PlayerFromTeamSelectionIndex", slotCtx, v2 =>
                                                    {
                                                        int a2 = 0;
                                                        var r2 = FMProtocol.TryExtractInteropRef(v2);
                                                        if (r2 != null) r2.TryGetValue(FMProtocol.KeyDref, out a2);
                                                        Plugin.Logger?.LogInfo($"[TacticWriter] PickXI Slot {liveSlot} (mask={ipMask}) <- Person {pUid} (unpicked retry -1) [after={a2}, expected={pUid}]");
                                                        afterCheck();
                                                    }, 0.8f);
                                                });
                                            }
                                            else
                                            {
                                                Plugin.Logger?.LogWarning($"[TacticWriter] PickXI Slot {liveSlot} (mask={ipMask}) <- Person {pUid} (from ts={effectiveSrcIdx}) mismatch: after={afterUid}");
                                                afterCheck();
                                            }
                                        }, 0.8f);
                                    });
                                };

                                // If target starter is currently in ANOTHER Starting XI slot (0..10), evict them off-pitch
                                // via a spare non-starter first so FM27 never crosses IP vs OOP slot assignments!
                                if (srcTsIdx >= 0 && srcTsIdx < 11 && srcTsIdx != liveSlot && spareUids.Count > 0)
                                {
                                    int spareUid = spareUids[spareCursor % spareUids.Count];
                                    spareCursor++;
                                    var spareRef = FMProtocol.BuildPersonRef(guid, spareUid);
                                    var spareCtx = new Dictionary<string, TypedValue> { ["Person"] = FMProtocol.DynInteropRef(spareRef) };
                                    uint srcMask = maskBySlot.TryGetValue(srcTsIdx, out uint sm) && sm > 0 ? sm : 0u;

                                    BindChannelClient.ReadPropWithContext(tacticRef, "TeamSelectionIndexFromPlayer", spareCtx, spTsTv =>
                                    {
                                        int spTsIdx = -1;
                                        if (FMProtocol.TryExtractInt(spTsTv, out int spParsed))
                                            spTsIdx = spParsed;

                                        if (spTsIdx < 0 || spTsIdx >= 11)
                                        {
                                            try
                                            {
                                                var evictPayload = FMProtocol.BuildSwapPlayerIntoSlotPayload(spareRef, spTsIdx, srcMask, srcTsIdx, includeNegativeSourceIdx: spTsIdx < 0);
                                                Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxSwapPlayers, tacticRef, evictPayload);
                                                Plugin.Logger?.LogInfo($"[TacticWriter] Evicted Person {pUid} from starter Slot {srcTsIdx} via spare {spareUid} (ts={spTsIdx}) to preserve IP/OOP pairing.");
                                            }
                                            catch { }

                                            BindChannelClient.Delay(0.10f, () =>
                                            {
                                                BindChannelClient.ReadPropWithContext(tacticRef, "TeamSelectionIndexFromPlayer", personCtx, newTsTv =>
                                                {
                                                    int newSrcIdx = -1;
                                                    if (FMProtocol.TryExtractInt(newTsTv, out int np)) newSrcIdx = np;
                                                    sendAndVerify(newSrcIdx, false, next);
                                                }, 0.8f);
                                            });
                                        }
                                        else
                                        {
                                            sendAndVerify(srcTsIdx, false, next);
                                        }
                                    }, 0.8f);
                                }
                                else
                                {
                                    sendAndVerify(srcTsIdx, false, next);
                                }
                            }, 0.8f);
                        }, 0.8f);
                    });
                }

                steps.Add(next =>
                {
                    try
                    {
                        Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxQuickPickUnpickedOnly, tacticRef, FMProtocol.DynBool(true));
                        Plugin.Logger?.LogInfo("[TacticWriter] Sent EventFmxQuickPickUnpickedOnly for bench seats.");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[TacticWriter] QuickPickUnpickedOnly err: {ex.Message}");
                    }
                    BindChannelClient.Delay(0.18f, next);
                });

                RunQueue(steps, 0, () => onDone?.Invoke(true, "Evolved XI + bench applied."));
            }, 1.5f);
        }

        private static Dictionary<string, TypedValue> BuildRoleContexts(List<string> ctxNames, int teamSelectionIndex, bool isInPossession, uint posMask)
        {
            var dict = new Dictionary<string, TypedValue>();
            foreach (var name in ctxNames)
            {
                string low = name.ToLowerInvariant();
                if (low.Contains("inpossession") || low.Contains("phase"))
                    dict[name] = FMProtocol.DynBool(isInPossession);
                else if (low.Contains("selection") || low.Contains("index") || low.Contains("slot"))
                    dict[name] = FMProtocol.DynInt(teamSelectionIndex);
                else if (low.Contains("position"))
                    dict[name] = FMProtocol.DynUInt(posMask);
            }
            if (dict.Count == 0)
            {
                dict["TeamSelectionIndex"] = FMProtocol.DynInt(teamSelectionIndex);
                dict["IsInPossession"] = FMProtocol.DynBool(isInPossession);
            }
            return dict;
        }

        private static Dictionary<string, TypedValue> BuildTiContexts(List<string> ctxNames, FmTeamInstruction axis)
        {
            var dict = new Dictionary<string, TypedValue>();
            foreach (var name in ctxNames)
            {
                string low = name.ToLowerInvariant();
                if (low.Contains("instruction") || low.Contains("type") || low.Contains("tactic"))
                    dict[name] = FMProtocol.DynInt((int)axis);
            }
            if (dict.Count == 0)
                dict["TeamInstruction"] = FMProtocol.DynInt((int)axis);
            return dict;
        }

        private static void RunQueue(List<Action<Action>> steps, int idx, Action onComplete)
        {
            if (idx >= steps.Count)
            {
                onComplete?.Invoke();
                return;
            }
            steps[idx](() => BindChannelClient.Delay(0.02f, () => RunQueue(steps, idx + 1, onComplete)));
        }

        private static List<LiveTacticSlot> ParseLiveTacticSlots(TypedValue tv)
        {
            var result = new List<LiveTacticSlot>();
            if (tv == null || tv.IsNull) return result;
            try
            {
                var obj = tv.Get();
                var list = obj?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                if (list == null) return result;

                for (int i = 0; i < list.Count; i++)
                {
                    var rec = list[i]?.Get()?.TryCast<SI.Core.Record>();
                    if (rec == null) continue;

                    int tsIdx = i;
                    uint ipMask = 0, oopMask = 0;
                    int pUid = 0;

                    var en = rec.GetEnumerator();
                    while (en.MoveNext())
                    {
                        var kv = en.Current;
                        if (kv.Key == FMProtocol.PropTeamSelectionIndex && FMProtocol.TryExtractInt(kv.Value, out int idx))
                            tsIdx = idx;
                        else if (kv.Key == FMProtocol.PropIpPosition && FMProtocol.TryExtractInt(kv.Value, out int ipm))
                            ipMask = (uint)ipm;
                        else if (kv.Key == FMProtocol.PropOopPosition && FMProtocol.TryExtractInt(kv.Value, out int oopm))
                            oopMask = (uint)oopm;
                        else if (kv.Key == FMProtocol.PropPerson)
                        {
                            var pr = FMProtocol.TryExtractInteropRef(kv.Value);
                            if (pr != null && pr.TryGetValue(FMProtocol.KeyDref, out int uid)) pUid = uid;
                        }
                    }

                    result.Add(new LiveTacticSlot
                    {
                        TeamSelectionIndex = tsIdx,
                        IpMask = ipMask,
                        OopMask = oopMask,
                        IpPos = MaskToPosId(ipMask),
                        OopPos = MaskToPosId(oopMask),
                        CurrentPlayerUid = pUid
                    });
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[TacticWriter] ParseLiveTacticSlots err: {ex.Message}");
            }
            return result;
        }

        private static int[] MatchEvolvedToLiveSlots(EvolvedSlot[] evolved, List<LiveTacticSlot> live)
        {
            var map = new int[11];
            for (int i = 0; i < 11; i++) map[i] = i;
            if (live == null || live.Count < 11) return map;

            // Exact minimum-distance 1-to-1 matching via HungarianSolver so evolved Slot s maps to FM27's live slot!
            var weights = new double[11, 11];
            for (int s = 0; s < 11; s++)
            {
                for (int l = 0; l < 11; l++)
                {
                    if ((s == 0) != (live[l].IpPos == FmPositionId.GK))
                    {
                        weights[s, l] = -1e6;
                        continue;
                    }
                    int ipDist = FormationCatalog.GridDistance(evolved[s].IpPos, live[l].IpPos);
                    int oopDist = FormationCatalog.GridDistance(evolved[s].OopPos, live[l].OopPos);
                    double exactBonus = (evolved[s].IpPos == live[l].IpPos ? 50.0 : 0.0) + (evolved[s].OopPos == live[l].OopPos ? 30.0 : 0.0);
                    weights[s, l] = 100.0 + exactBonus - (ipDist * 10.0 + oopDist * 6.0);
                }
            }

            var assign = HungarianSolver.SolveMaxWeight(weights);
            for (int s = 0; s < 11; s++)
            {
                int l = assign.ColForRow[s];
                map[s] = (l >= 0 && l < live.Count) ? live[l].TeamSelectionIndex : s;
            }
            return map;
        }

        private static FmPositionId MaskToPosId(uint mask)
        {
            bool left = (mask & 0x100000u) != 0;
            bool right = (mask & 0x200000u) != 0;
            uint baseMask = mask & 0xFFFFFu;
            switch (baseMask)
            {
                case 1u: return FmPositionId.GK;
                case 4u: return FmPositionId.DR;
                case 8u: return FmPositionId.DL;
                case 16u: return left ? FmPositionId.DCL : (right ? FmPositionId.DCR : FmPositionId.DC);
                case 32u: return FmPositionId.WBR;
                case 64u: return FmPositionId.WBL;
                case 128u: return left ? FmPositionId.DML : (right ? FmPositionId.DMR : FmPositionId.DMC);
                case 256u: return FmPositionId.MR;
                case 512u: return FmPositionId.ML;
                case 1024u: return left ? FmPositionId.MCL : (right ? FmPositionId.MCR : FmPositionId.MC);
                case 2048u: return FmPositionId.AMR;
                case 4096u: return FmPositionId.AML;
                case 8192u: return left ? FmPositionId.AMCL : (right ? FmPositionId.AMCR : FmPositionId.AMC);
                case 16384u: return left ? FmPositionId.STL : (right ? FmPositionId.STR : FmPositionId.ST);
                case 32768u: return FmPositionId.STR;
                case 65536u: return FmPositionId.STL;
                default: return FmPositionId.MC;
            }
        }

        private static uint PosIdToMask(FmPositionId pos)
        {
            switch (pos)
            {
                case FmPositionId.GK: return 1u;
                case FmPositionId.DR: return 4u;
                case FmPositionId.DL: return 8u;
                case FmPositionId.DCL: return 16u | 0x100000u;
                case FmPositionId.DC: return 16u;
                case FmPositionId.DCR: return 16u | 0x200000u;
                case FmPositionId.WBR: return 32u;
                case FmPositionId.WBL: return 64u;
                case FmPositionId.DML: return 128u | 0x100000u;
                case FmPositionId.DMC: return 128u;
                case FmPositionId.DMR: return 128u | 0x200000u;
                case FmPositionId.MR: return 256u;
                case FmPositionId.ML: return 512u;
                case FmPositionId.MCL: return 1024u | 0x100000u;
                case FmPositionId.MC: return 1024u;
                case FmPositionId.MCR: return 1024u | 0x200000u;
                case FmPositionId.AMR: return 2048u;
                case FmPositionId.AML: return 4096u;
                case FmPositionId.AMCL: return 8192u | 0x100000u;
                case FmPositionId.AMC: return 8192u;
                case FmPositionId.AMCR: return 8192u | 0x200000u;
                case FmPositionId.STL: return 16384u | 0x100000u;
                case FmPositionId.ST: return 16384u;
                case FmPositionId.STR: return 16384u | 0x200000u;
                default: return 0u;
            }
        }
    }
}
