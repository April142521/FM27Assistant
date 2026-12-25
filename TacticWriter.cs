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
            Action<bool, string> onDone)
        {
            if (IsBusy)
            {
                onDone?.Invoke(false, "TacticWriter is already busy.");
                return;
            }
            if (tactic == null || tactic.Slots == null || tactic.Slots.Length < 11)
            {
                onDone?.Invoke(false, "No valid evolved tactic selected.");
                return;
            }
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null || Plugin.SessionGuid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                onDone?.Invoke(false, "Session not ready (open Tactics screen once).");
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

                // Step 3: Set IP Formation then OOP Formation
                BindChannelClient.Delay(0.15f, () =>
                {
                    Status = $"Applying IP ({tactic.IpFormation}) & OOP ({tactic.OopFormation})...";
                    SendFormationChange(tacticRef, tactic.IpFormation, isInPossession: true);

                    BindChannelClient.Delay(0.25f, () =>
                    {
                        SendFormationChange(tacticRef, tactic.OopFormation, isInPossession: false);

                        // Step 4: Read live TacticalPositionsCombined to get FM27's exact 0..10 slot mapping!
                        BindChannelClient.Delay(0.35f, () =>
                        {
                            Status = "Reading live FM27 0..10 slot layout...";
                            BindChannelClient.ReadProp(tacticRef, "TacticalPositionsCombined", tv =>
                            {
                                var liveSlots = ParseLiveTacticSlots(tv);
                                Plugin.Logger?.LogInfo($"[TacticWriter] Live TacticalPositionsCombined count={liveSlots.Count}");

                                // Match each evolved slot to FM27's exact live TeamSelectionIndex (0..10)
                                var slotMap = MatchEvolvedToLiveSlots(tactic.Slots, liveSlots);

                                // Step 5: Write all 11 IP & 11 OOP roles using runtime-resolved contexts
                                WriteRolesAndInstructions(tacticRef, tactic, snapshot, slotMap, liveSlots, includeYouthAndReserves, pickStartingXi, onDone);
                            }, 2.5f);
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
                        onDone?.Invoke(false, msg);
                        return;
                    }
                    proceedWithSlot();
                }, 2.0f);
            }
        }

        private static void SendFormationChange(TeamTacticReference tacticRef, FmFormation formation, bool isInPossession)
        {
            try
            {
                // EventFmxChangeFormation (95) with Formation + IsInPossession
                var payload = new DynamicReference();
                payload[FMProtocol.PropPropertyValue] = FMProtocol.DynInt((int)formation);
                payload[FMProtocol.PropIsInPossession] = FMProtocol.DynBool(isInPossession);
                Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxChangeFormation, tacticRef, FMProtocol.DynRef(payload));
                Plugin.Logger?.LogInfo($"[TacticWriter] Sent EventFmxChangeFormation({formation}={(int)formation}, IP={isInPossession})");
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[TacticWriter] ChangeFormation({formation}, IP={isInPossession}) err: {ex.Message}");
            }
        }

        private static void WriteRolesAndInstructions(
            TeamTacticReference tacticRef,
            EvolvedTactic tactic,
            SquadSnapshot snapshot,
            int[] liveIdxForEvolvedSlot,
            List<LiveTacticSlot> liveSlots,
            bool includeYouthAndReserves,
            bool pickStartingXi,
            Action<bool, string> onDone)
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

            // 2. Write 11 IP roles & 11 OOP roles
            var liveByIdx = liveSlots.ToDictionary(x => x.TeamSelectionIndex);
            for (int s = 0; s < 11; s++)
            {
                var evSlot = tactic.Slots[s];
                int liveIdx = liveIdxForEvolvedSlot[s];
                uint ipMask = liveByIdx.TryGetValue(liveIdx, out var ls) ? ls.IpMask : PosIdToMask(evSlot.IpPos);
                uint oopMask = liveByIdx.TryGetValue(liveIdx, out var ls2) ? ls2.OopMask : PosIdToMask(evSlot.OopPos);

                actions.Add(next =>
                {
                    Status = $"Writing IP role {evSlot.IpPos}: {evSlot.IpRole}...";
                    var ctx = BuildRoleContexts(roleCtxNames, liveIdx, isInPossession: true, ipMask);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)evSlot.IpRole), diag =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} IP Role {evSlot.IpRole} -> {diag}");
                        next();
                    }, 1.6f);
                });

                actions.Add(next =>
                {
                    Status = $"Writing OOP role {evSlot.OopPos}: {evSlot.OopRole}...";
                    var ctx = BuildRoleContexts(roleCtxNames, liveIdx, isInPossession: false, oopMask);
                    BindChannelClient.WritePropWithContextDiag(tacticRef, "PositionRole", ctx, FMProtocol.DynULong((ulong)evSlot.OopRole), diag =>
                    {
                        Plugin.Logger?.LogInfo($"[TacticWriter] Slot {liveIdx} OOP Role {evSlot.OopRole} -> {diag}");
                        next();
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
                    onDone?.Invoke(true, Status);
                    return;
                }

                // Resolve match-fit starters (protecting season healthy plan while patching any <=28d knock)
                var savedState = EvolvedTacticState.FromEvolved(tactic, Plugin.CurrentClubUid, Plugin.CurrentTeamUid, TacticManager.TargetTacticSlot);
                var resolved = snapshot != null
                    ? MatchdayLineupResolver.Resolve(savedState, snapshot, includeYouthAndReserves)
                    : null;

                var orderedForLiveSlots = new int[11];
                for (int s = 0; s < 11; s++)
                {
                    int uid = (resolved != null && resolved.Valid) ? resolved.StarterUids[s] : tactic.Slots[s].PlayerUid;
                    int liveIdx = liveIdxForEvolvedSlot[s];
                    if (liveIdx >= 0 && liveIdx < 11)
                        orderedForLiveSlots[liveIdx] = uid;
                }

                ApplyMatchdayLineupOnly(tacticRef, orderedForLiveSlots, (ok, msg) =>
                {
                    IsBusy = false;
                    Status = ok ? $"Applied tactic + XI ({tactic.SummaryLine})!" : $"Applied tactic (XI note: {msg})";
                    onDone?.Invoke(true, Status);
                });
            });
        }

        public static void ApplyMatchdayLineupOnly(TacticReference tacticRef, int[] starterUidsByLiveSlot, Action<bool, string> onDone)
        {
            if (Plugin.LiveInterop == null || tacticRef == null || starterUidsByLiveSlot == null || starterUidsByLiveSlot.Length < 11)
            {
                onDone?.Invoke(false, "Invalid lineup args.");
                return;
            }

            Status = "Applying evolved Starting XI...";
            int guid = Plugin.SessionGuid;

            // Dispatch EventFmxTeamSelectionPickPlayer for slots 0..10 spaced gently, then EventFmxQuickPickUnpickedOnly for bench
            var steps = new List<Action<Action>>();
            for (int slot = 0; slot < 11; slot++)
            {
                int liveSlot = slot;
                int pUid = starterUidsByLiveSlot[liveSlot];
                if (pUid <= 0) continue;

                steps.Add(next =>
                {
                    try
                    {
                        var payload = new DynamicReference();
                        payload[FMProtocol.PropTeamSelectionIndex] = FMProtocol.DynInt(liveSlot);
                        payload[FMProtocol.PropPerson] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, pUid));
                        payload[FMProtocol.PropPlayer] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, pUid));
                        Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxTeamSelectionPickPlayer, tacticRef, FMProtocol.DynRef(payload));
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[TacticWriter] PickPlayer slot={liveSlot} uid={pUid} err: {ex.Message}");
                    }
                    BindChannelClient.Delay(0.04f, next);
                });
            }

            steps.Add(next =>
            {
                try
                {
                    // Auto-fill bench seats (subs + backup GK) without overwriting our 11 locked starters!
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
