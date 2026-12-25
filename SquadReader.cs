using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FM.UI;
using FM27Assistant.TacticCore;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Async club-wide squad reader over FM27's official Bindings layer.
    /// Scans First Team + Reserve/U21/U18 sub-teams under CurrentClubUid, deduplicates PersonUids,
    /// extracts 36 outfield + 13 GK attributes (by language-independent AttributeTypeInfo.ID),
    /// 24 positional naturalness scores, left/right foot ratings, and injury/suspension/condition/status flags.
    /// </summary>
    internal static class SquadReader
    {
        public static bool IsBusy { get; private set; }
        public static string Status { get; private set; } = "Idle.";

        private static readonly HashSet<int> LoggedUnknownAttrIds = new HashSet<int>();
        private static Dictionary<string, List<string>> _personPropContexts;
        private static bool _personSchemaLogged = false;

        private static Dictionary<string, List<string>> GetPersonPropContextMap()
        {
            if (_personPropContexts != null) return _personPropContexts;
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var props = new Il2CppSystem.Collections.Generic.List<SI.Bindable.Reference.Core.PropertyID>();
                PersonReference.GetPropertiesInternal(props);
                for (int i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    string raw = p.ToString();
                    int colon = raw.IndexOf(':');
                    string propName = colon > 0 ? raw.Substring(0, colon) : raw;

                    var ctxs = new Il2CppSystem.Collections.Generic.List<SI.Bindable.Reference.Core.ContextID>();
                    PersonReference.GetContextsInternal(p.ID, ctxs);
                    if (ctxs.Count > 0)
                    {
                        var names = new List<string>(ctxs.Count);
                        for (int c = 0; c < ctxs.Count; c++)
                        {
                            string craw = ctxs[c].ToString();
                            int cc = craw.IndexOf(':');
                            names.Add(cc > 0 ? craw.Substring(0, cc) : craw);
                        }
                        map[propName] = names;
                    }
                }

                if (!_personSchemaLogged)
                {
                    _personSchemaLogged = true;
                    string[] watch = { "AttributesTechnical", "AttributesMental", "AttributesPhysical", "AttributesGoalkeeping", "PlayerStatusFlagsForTeam", "PositionAptitudeList", "TacticsUnavailabilityStatus" };
                    foreach (var w in watch)
                    {
                        string ctxStr = map.TryGetValue(w, out var lst) ? string.Join(",", lst) : "(none)";
                        Plugin.Logger?.LogInfo($"[SquadReader] PersonProp '{w}' required contexts=[{ctxStr}]");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[SquadReader] GetPersonPropContextMap err: {ex.Message}");
            }
            _personPropContexts = map;
            return map;
        }

        private static Dictionary<string, TypedValue> BuildPersonContexts(string propName, int guid, int teamUid)
        {
            var map = GetPersonPropContextMap();
            if (!map.TryGetValue(propName, out var req) || req == null || req.Count == 0)
                return null;

            var dict = new Dictionary<string, TypedValue>();
            foreach (var name in req)
            {
                string low = name.ToLowerInvariant();
                if (low == "human" || low.Contains("human") || low.Contains("manager"))
                {
                    if (Plugin.HumanUid > 0)
                        dict[name] = FMProtocol.DynInteropRef(FMProtocol.BuildPersonRef(guid, Plugin.HumanUid));
                }
                else if (low == "team" || low.Contains("team"))
                {
                    int t = teamUid > 0 ? teamUid : Plugin.CurrentTeamUid;
                    if (t > 0)
                        dict[name] = FMProtocol.DynInteropRef(FMProtocol.BuildTeamRef(guid, t));
                }
                else if (low.Contains("tactic"))
                {
                    if (Plugin.CurrentTeamUid > 0)
                        dict[name] = FMProtocol.DynInteropRef(FMProtocol.BuildTeamTacticRef(guid, Plugin.CurrentTeamUid, 1));
                }
                else if (low.Contains("inpossession"))
                {
                    dict[name] = FMProtocol.DynBool(true);
                }
                else if (low.Contains("role") || low.Contains("position"))
                {
                    dict[name] = FMProtocol.DynUInt(0u);
                }
            }
            return dict.Count > 0 ? dict : null;
        }

        private static void ReadPersonProp(PlayerEntry entry, string propName, Action<TypedValue> onDone, float timeoutSec)
        {
            var ctx = BuildPersonContexts(propName, Plugin.SessionGuid, entry.SourceTeamUid);
            BindChannelClient.ReadPropWithContext(entry.Ref, propName, ctx, onDone, timeoutSec);
        }

        public static void CaptureClubSquad(bool includeYouthAndReserves, Action<SquadSnapshot, string> onDone)
        {
            StartCapture(cachedBase: null, matchdayRefreshOnly: false, includeYouthAndReserves: includeYouthAndReserves, onDone: onDone);
        }

        public static void CaptureMatchdayAvailability(SquadSnapshot cachedOrNull, bool includeYouthAndReserves, Action<SquadSnapshot, string> onDone)
        {
            StartCapture(cachedBase: cachedOrNull, matchdayRefreshOnly: cachedOrNull != null, includeYouthAndReserves: includeYouthAndReserves, onDone: onDone);
        }

        private sealed class TeamSlot
        {
            public int TeamUid;
            public SquadTier Tier;
            public TeamReference Ref;
        }

        private sealed class PlayerEntry
        {
            public int PersonUid;
            public SquadTier Tier;
            public int SourceTeamUid;
            public PersonReference Ref;
        }

        private static void StartCapture(SquadSnapshot cachedBase, bool matchdayRefreshOnly, bool includeYouthAndReserves, Action<SquadSnapshot, string> onDone)
        {
            if (IsBusy)
            {
                onDone?.Invoke(null, "SquadReader is already busy.");
                return;
            }
            if (Plugin.LiveBindings == null || Plugin.SessionGuid <= 0 || Plugin.CurrentTeamUid <= 0)
            {
                onDone?.Invoke(null, "Session not ready (open Squad or Tactics screen once).");
                return;
            }

            IsBusy = true;
            Status = matchdayRefreshOnly ? "Refreshing matchday fitness..." : "Resolving club teams...";

            int guid = Plugin.SessionGuid;
            int firstTeamUid = Plugin.CurrentTeamUid;
            var firstTeamRef = FMProtocol.BuildTeamRef(guid, firstTeamUid);

            // Step 1: Ensure we have CurrentClubUid & Club Name
            int clubUid = Plugin.CurrentClubUid;
            if (clubUid > 0)
            {
                ReadClubNameAndTeams(guid, clubUid, firstTeamUid, firstTeamRef, cachedBase, matchdayRefreshOnly, includeYouthAndReserves, onDone);
            }
            else
            {
                BindChannelClient.ReadProp(firstTeamRef, "Club", tv =>
                {
                    var clubRef = FMProtocol.TryExtractInteropRef(tv);
                    int resolvedClub = 0;
                    if (clubRef != null && clubRef.TryGetValue(FMProtocol.KeyDref, out int c) && c > 0)
                    {
                        resolvedClub = c;
                        Plugin.CurrentClubUid = c;
                    }
                    ReadClubNameAndTeams(guid, resolvedClub, firstTeamUid, firstTeamRef, cachedBase, matchdayRefreshOnly, includeYouthAndReserves, onDone);
                }, 2.0f);
            }
        }

        private static void ReadClubNameAndTeams(
            int guid, int clubUid, int firstTeamUid, TeamReference firstTeamRef,
            SquadSnapshot cachedBase, bool matchdayRefreshOnly, bool includeYouthAndReserves,
            Action<SquadSnapshot, string> onDone)
        {
            string clubName = "";
            var teams = new List<TeamSlot>
            {
                new TeamSlot { TeamUid = firstTeamUid, Tier = SquadTier.FirstTeam, Ref = firstTeamRef }
            };

            // Read first team name + optionally youth teams from ClubReference
            int pending = 1;
            Action checkTeamsDone = () =>
            {
                pending--;
                if (pending > 0) return;
                ReadAllTeamRosters(guid, clubUid, firstTeamUid, clubName, teams, cachedBase, matchdayRefreshOnly, onDone);
            };

            BindChannelClient.ReadProp(firstTeamRef, "Name", tv =>
            {
                clubName = FMProtocol.CleanDisplayName(FMProtocol.TryExtractString(tv));
                checkTeamsDone();
            }, 2.0f);

            if (includeYouthAndReserves && clubUid > 0)
            {
                var clubRef = FMProtocol.BuildClubRef(guid, clubUid);
                var youthProps = new (string Prop, SquadTier Tier)[]
                {
                    ("HighestLevelYouthTeam", SquadTier.ReserveOrU21),
                    ("SecondHighestLevelYouthTeam", SquadTier.YouthU18),
                    ("YouthTeam3", SquadTier.YouthU18)
                };

                pending += youthProps.Length;
                foreach (var yp in youthProps)
                {
                    var tier = yp.Tier;
                    BindChannelClient.ReadProp(clubRef, yp.Prop, tv =>
                    {
                        try
                        {
                            var tref = FMProtocol.TryExtractInteropRef(tv);
                            if (tref != null && tref.TryGetValue(FMProtocol.KeyDref, out int tUid) && tUid > 0)
                            {
                                bool exists = false;
                                for (int i = 0; i < teams.Count; i++)
                                    if (teams[i].TeamUid == tUid) { exists = true; break; }
                                if (!exists)
                                    teams.Add(new TeamSlot { TeamUid = tUid, Tier = tier, Ref = FMProtocol.BuildTeamRef(guid, tUid) });
                            }
                        }
                        catch { }
                        checkTeamsDone();
                    }, 1.8f);
                }
            }
        }

        private static void ReadAllTeamRosters(
            int guid, int clubUid, int firstTeamUid, string clubName, List<TeamSlot> teams,
            SquadSnapshot cachedBase, bool matchdayRefreshOnly,
            Action<SquadSnapshot, string> onDone)
        {
            Status = $"Reading rosters from {teams.Count} club team(s)...";
            var byUid = new Dictionary<int, PlayerEntry>();
            int pending = teams.Count;

            foreach (var team in teams)
            {
                var slot = team;
                BindChannelClient.ReadProp(slot.Ref, "Players", tv =>
                {
                    try
                    {
                        var refs = FMProtocol.ExtractInteropRefList(tv);
                        for (int i = 0; i < refs.Count; i++)
                        {
                            var r = refs[i];
                            if (r != null && r.TryGetValue(FMProtocol.KeyDref, out int pUid) && pUid > 0)
                            {
                                if (!byUid.TryGetValue(pUid, out var existing) || slot.Tier < existing.Tier)
                                {
                                    byUid[pUid] = new PlayerEntry
                                    {
                                        PersonUid = pUid,
                                        Tier = slot.Tier,
                                        SourceTeamUid = slot.TeamUid,
                                        Ref = FMProtocol.BuildPersonRef(guid, pUid)
                                    };
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[SquadReader] Players list err team={slot.TeamUid}: {ex.Message}");
                    }

                    pending--;
                    if (pending == 0)
                    {
                        var entries = byUid.Values.OrderBy(e => e.Tier).ThenBy(e => e.PersonUid).ToList();
                        if (entries.Count == 0)
                        {
                            IsBusy = false;
                            Status = "Failed: 0 players found.";
                            onDone?.Invoke(null, "0 players returned from club teams.");
                            return;
                        }

                        var snapshot = new SquadSnapshot
                        {
                            ClubUid = clubUid,
                            FirstTeamUid = firstTeamUid,
                            ClubName = string.IsNullOrEmpty(clubName) ? $"Team {firstTeamUid}" : clubName,
                            CapturedAtIso = System.DateTime.UtcNow.ToString("o"),
                            Players = new List<SquadPlayer>(entries.Count)
                        };

                        var cachedByUid = new Dictionary<int, SquadPlayer>();
                        if (cachedBase != null && cachedBase.Players != null)
                        {
                            foreach (var cp in cachedBase.Players)
                                if (cp != null && cp.PersonUid > 0) cachedByUid[cp.PersonUid] = cp;
                        }

                        ReadPlayersInBatches(entries, 0, snapshot, cachedByUid, matchdayRefreshOnly, onDone);
                    }
                }, 2.2f);
            }
        }

        private static void ReadPlayersInBatches(
            List<PlayerEntry> entries,
            int offset,
            SquadSnapshot snapshot,
            Dictionary<int, SquadPlayer> cachedByUid,
            bool matchdayRefreshOnly,
            Action<SquadSnapshot, string> onDone)
        {
            if (offset >= entries.Count)
            {
                IsBusy = false;
                Status = $"Read {snapshot.Players.Count} players ({snapshot.ClubName}).";
                if (!matchdayRefreshOnly)
                {
                    try
                    {
                        string snapPath = Path.Combine(Plugin.LogDir, "squad_snapshot.json");
                        EvolvedTacticStore.SaveSnapshot(snapPath, snapshot);
                        Plugin.Logger?.LogInfo($"[SquadReader] Saved snapshot ({snapshot.Players.Count} players) -> {snapPath}");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger?.LogWarning($"[SquadReader] SaveSnapshot err: {ex.Message}");
                    }
                }
                onDone?.Invoke(snapshot, null);
                return;
            }

            int batchSize = matchdayRefreshOnly ? 10 : 4;
            int end = Math.Min(entries.Count, offset + batchSize);
            int remaining = end - offset;
            Status = matchdayRefreshOnly
                ? $"Matchday check: {offset}/{entries.Count}..."
                : $"Reading squad: {offset}/{entries.Count} players...";

            for (int i = offset; i < end; i++)
            {
                var entry = entries[i];
                bool reuseCached = matchdayRefreshOnly && cachedByUid.TryGetValue(entry.PersonUid, out var cached);
                SquadPlayer cachedPlayer = reuseCached ? cachedByUid[entry.PersonUid] : null;

                ReadSinglePlayer(entry, cachedPlayer, player =>
                {
                    if (player != null)
                        snapshot.Players.Add(player);

                    remaining--;
                    if (remaining == 0)
                    {
                        BindChannelClient.Delay(matchdayRefreshOnly ? 0.01f : 0.03f, () =>
                            ReadPlayersInBatches(entries, end, snapshot, cachedByUid, matchdayRefreshOnly, onDone));
                    }
                });
            }
        }

        private static void ReadSinglePlayer(PlayerEntry entry, SquadPlayer cachedAttrs, Action<SquadPlayer> onDone)
        {
            var player = new SquadPlayer
            {
                PersonUid = entry.PersonUid,
                Name = cachedAttrs != null ? cachedAttrs.Name : $"Player_{entry.PersonUid}",
                Age = cachedAttrs != null ? cachedAttrs.Age : 23,
                Tier = entry.Tier,
                SourceTeamUid = entry.SourceTeamUid,
                Attrs = cachedAttrs != null ? cachedAttrs.Attrs : new PlayerAttributes(),
                PositionFamiliarity = cachedAttrs != null ? (int[])cachedAttrs.PositionFamiliarity.Clone() : new int[25],
                ConditionPct = 100
            };

            bool fullRead = cachedAttrs == null;
            float tShort = fullRead ? 1.5f : 0.75f;
            int pending = fullRead ? 16 : 6;
            Action doneOne = () =>
            {
                pending--;
                if (pending == 0) onDone?.Invoke(player);
            };

            // Always read live availability & fitness (6 fast props, with auto-resolved contexts!)
            ReadPersonProp(entry, "Condition", tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int c)) player.ConditionPct = Math.Max(0, Math.Min(100, c));
                doneOne();
            }, tShort);

            ReadPersonProp(entry, "Fatigue", tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int fat) && fat >= 600)
                    player.IsHeavyFatigue = true;
                doneOne();
            }, tShort);

            ReadPersonProp(entry, "CurrentInjury", tv =>
            {
                ParseCurrentInjury(tv, player);
                doneOne();
            }, tShort);

            ReadPersonProp(entry, "PlayerStatusFlagsForTeam", tv =>
            {
                ParseStatusFlags(tv, player);
                doneOne();
            }, tShort);

            ReadPersonProp(entry, "TacticsUnavailabilityStatus", tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int u) && u >= 0 && !player.IsInjured)
                    player.IsSuspended = true;
                doneOne();
            }, tShort);

            ReadPersonProp(entry, "IsTrialIn", tv =>
            {
                if (FMProtocol.TryExtractBool(tv, out bool tr) && tr) player.IsTrialist = true;
                doneOne();
            }, tShort);

            if (!fullRead) return;

            // Full attribute & positional read (10 additional props, with auto-resolved contexts!)
            ReadPersonProp(entry, "Name", tv =>
            {
                string nm = FMProtocol.CleanDisplayName(FMProtocol.TryExtractString(tv));
                if (!string.IsNullOrEmpty(nm)) player.Name = nm;
                doneOne();
            }, 1.8f);

            ReadPersonProp(entry, "Age", tv =>
            {
                if (FMProtocol.TryExtractInt(tv, out int age) && age > 10 && age < 65) player.Age = age;
                doneOne();
            }, 1.5f);

            ReadPersonProp(entry, "Footedness", tv =>
            {
                ParseFootedness(tv, player.Attrs);
                doneOne();
            }, 1.5f);

            ReadPersonProp(entry, "PositionAptitudeList", tv =>
            {
                ParsePositions(tv, player.PositionFamiliarity);
                doneOne();
            }, 1.8f);

            ReadPersonProp(entry, "AttributesTechnical", tv => { ParseAttributeList(tv, player.Attrs, false); doneOne(); }, 1.8f);
            ReadPersonProp(entry, "AttributesSetPieces", tv => { ParseAttributeList(tv, player.Attrs, false); doneOne(); }, 1.8f);
            ReadPersonProp(entry, "AttributesMental", tv => { ParseAttributeList(tv, player.Attrs, false); doneOne(); }, 1.8f);
            ReadPersonProp(entry, "AttributesPhysical", tv => { ParseAttributeList(tv, player.Attrs, false); doneOne(); }, 1.8f);
            ReadPersonProp(entry, "AttributesGoalkeeping", tv => { ParseAttributeList(tv, player.Attrs, true); doneOne(); }, 1.8f);
            ReadPersonProp(entry, "AttributesTechnicalGoalkeeping", tv => { ParseAttributeList(tv, player.Attrs, true); doneOne(); }, 1.8f);
        }

        private static void ParseCurrentInjury(TypedValue tv, SquadPlayer p)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var rec = tv.Get()?.TryCast<SI.Core.Record>();
                if (rec == null) return;
                if (TryGetRecValue(rec, FMProtocol.PropInjuryIsActive, out var activeTv) && FMProtocol.TryExtractBool(activeTv, out bool active) && active)
                {
                    p.IsInjured = true;
                    if (TryGetRecValue(rec, FMProtocol.PropInjuryReturnDays, out var retTv) && FMProtocol.TryExtractInt(retTv, out int retDays) && retDays > 0)
                        p.InjuryDaysRemaining = retDays;
                    else if (TryGetRecValue(rec, FMProtocol.PropInjuryDurationDays, out var durTv) && FMProtocol.TryExtractInt(durTv, out int durDays) && durDays > 0)
                        p.InjuryDaysRemaining = durDays;
                    else
                        p.InjuryDaysRemaining = 7;
                }
            }
            catch { }
        }

        private static void ParseStatusFlags(TypedValue tv, SquadPlayer p)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var items = ExtractRecords(tv);
                foreach (var rec in items)
                {
                    int flag = -1;
                    if (TryGetRecValue(rec, FMProtocol.PropStatusFlag, out var fTv))
                        FMProtocol.TryExtractInt(fTv, out flag);

                    int inelig = 0;
                    if (TryGetRecValue(rec, FMProtocol.PropIneligibilityReason, out var inTv))
                        FMProtocol.TryExtractInt(inTv, out inelig);
                    if (inelig > 0) p.IsIneligible = true;

                    string shortStr = TryGetRecValue(rec, FMProtocol.PropStatusTitleShort, out var sTv) ? FMProtocol.TryExtractString(sTv) : "";
                    string fullStr = TryGetRecValue(rec, FMProtocol.PropStatusTitleFull, out var lTv) ? FMProtocol.TryExtractString(lTv) : "";
                    string combined = (shortStr + " " + fullStr).ToLowerInvariant();

                    if (flag == 5 || combined.Contains("挂牌") || combined.Contains("转会名单") || combined.Contains("transfer listed") || shortStr == "Lst")
                        p.IsTransferListed = true;
                    if (combined.Contains("停赛") || combined.Contains("禁赛") || combined.Contains("suspend") || shortStr == "Sus" || shortStr == "Ban")
                        p.IsSuspended = true;
                    if (combined.Contains("租出") || combined.Contains("已外租") || combined.Contains("out on loan"))
                        p.IsLoanedOut = true;
                    else if (combined.Contains("租入") || combined.Contains("租借加盟") || combined.Contains("on loan"))
                        p.IsLoanedIn = true;
                    if (combined.Contains("试训") || combined.Contains("trial"))
                        p.IsTrialist = true;
                    if (combined.Contains("即将离队") || combined.Contains("已达成转会") || combined.Contains("leaving"))
                        p.IsLeaving = true;
                    if (combined.Contains("劳工证") || combined.Contains("work permit") || combined.Contains("未注册") || combined.Contains("unregistered"))
                        p.IsIneligible = true;
                }
            }
            catch { }
        }

        private static void ParseFootedness(TypedValue tv, PlayerAttributes a)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var rec = tv.Get()?.TryCast<SI.Core.Record>();
                if (rec == null) return;
                if (TryGetRecValue(rec, FMProtocol.PropLeftFootedness, out var lTv) && FMProtocol.TryExtractInt(lTv, out int lf) && lf >= 1 && lf <= 20)
                    a.LeftFoot = lf;
                if (TryGetRecValue(rec, FMProtocol.PropRightFootedness, out var rTv) && FMProtocol.TryExtractInt(rTv, out int rf) && rf >= 1 && rf <= 20)
                    a.RightFoot = rf;
            }
            catch { }
        }

        private static void ParsePositions(TypedValue tv, int[] fam)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var items = ExtractRecords(tv);
                foreach (var rec in items)
                {
                    if (!TryGetRecValue(rec, FMProtocol.PropPosition, out var posTv) || !FMProtocol.TryExtractInt(posTv, out int mask))
                        continue;
                    if (!TryGetRecValue(rec, FMProtocol.PropPropertyValue, out var valTv) || !FMProtocol.TryExtractInt(valTv, out int v))
                        continue;
                    v = Math.Max(0, Math.Min(20, v));

                    void SetPos(FmPositionId pid)
                    {
                        int idx = (int)pid;
                        if (v > fam[idx]) fam[idx] = v;
                    }

                    // Exact PlayingDataFlags.PositionMask bit values verified from FM.UI.dll
                    switch ((uint)mask)
                    {
                        case 1u: SetPos(FmPositionId.GK); break;
                        case 4u: SetPos(FmPositionId.DR); break;
                        case 8u: SetPos(FmPositionId.DL); break;
                        case 16u: SetPos(FmPositionId.DCL); SetPos(FmPositionId.DC); SetPos(FmPositionId.DCR); break;
                        case 32u: SetPos(FmPositionId.WBR); break;
                        case 64u: SetPos(FmPositionId.WBL); break;
                        case 128u: SetPos(FmPositionId.DML); SetPos(FmPositionId.DMC); SetPos(FmPositionId.DMR); break;
                        case 256u: SetPos(FmPositionId.MR); break;
                        case 512u: SetPos(FmPositionId.ML); break;
                        case 1024u: SetPos(FmPositionId.MCL); SetPos(FmPositionId.MC); SetPos(FmPositionId.MCR); break;
                        case 2048u: SetPos(FmPositionId.AMR); break;
                        case 4096u: SetPos(FmPositionId.AML); break;
                        case 8192u: SetPos(FmPositionId.AMCL); SetPos(FmPositionId.AMC); SetPos(FmPositionId.AMCR); break;
                        case 16384u: SetPos(FmPositionId.STL); SetPos(FmPositionId.ST); SetPos(FmPositionId.STR); break;
                    }
                }
            }
            catch { }
        }

        private static void ParseAttributeList(TypedValue tv, PlayerAttributes a, bool isGkList)
        {
            if (tv == null || tv.IsNull) return;
            try
            {
                var items = ExtractRecords(tv);
                foreach (var itemRec in items)
                {
                    if (!TryGetRecValue(itemRec, FMProtocol.PropAttrTypeInfo, out var infoTv)) continue;
                    if (!TryGetRecValue(itemRec, FMProtocol.PropAttrValues, out var valsTv)) continue;

                    var infoRec = infoTv.Get()?.TryCast<SI.Core.Record>();
                    var valsRec = valsTv.Get()?.TryCast<SI.Core.Record>();
                    if (infoRec == null || valsRec == null) continue;

                    if (!TryGetRecValue(infoRec, FMProtocol.PropId, out var idTv) || !FMProtocol.TryExtractInt(idTv, out int attrId))
                        continue;

                    int attrVal = 10;
                    if (TryGetRecValue(valsRec, FMProtocol.PropAttrMaxValue, out var maxTv) && FMProtocol.TryExtractInt(maxTv, out int mx) && mx > 0)
                    {
                        if (TryGetRecValue(valsRec, FMProtocol.PropAttrMinValue, out var minTv) && FMProtocol.TryExtractInt(minTv, out int mn) && mn > 0)
                            attrVal = (mn + mx + 1) / 2;
                        else
                            attrVal = mx;
                    }
                    else if (TryGetRecValue(valsRec, FMProtocol.PropPropertyValue, out var pvTv) && FMProtocol.TryExtractInt(pvTv, out int pv) && pv > 0)
                    {
                        attrVal = pv;
                    }
                    attrVal = Math.Max(1, Math.Min(20, attrVal));

                    string attrName = TryGetRecValue(infoRec, FMProtocol.PropName, out var nmTv) ? FMProtocol.TryExtractString(nmTv) : "";
                    AssignAttributeById(a, attrId, attrVal, attrName, isGkList);
                }
            }
            catch { }
        }

        private static void AssignAttributeById(PlayerAttributes a, int id, int val, string name, bool isGkList)
        {
            switch (id)
            {
                // Goalkeeping (1..10)
                case 1: a.AerialReach = val; return;
                case 2: a.CommandOfArea = val; return;
                case 3: a.Eccentricity = val; return;
                case 4: a.Handling = val; return;
                case 5: a.Kicking = val; return;
                case 6: a.Reflexes = val; return;
                case 7: a.RushingOut = val; return;
                case 8: a.Punching = val; return;
                case 9: a.Throwing = val; return;
                case 10: a.OneOnOnes = val; return;

                // Technical (11..24)
                case 11: a.Crossing = val; return;
                case 12: a.Dribbling = val; return;
                case 13: a.Finishing = val; return;
                case 14: a.Heading = val; return;
                case 15: a.LongShots = val; return;
                case 16: a.LongThrows = val; return;
                case 17: a.Marking = val; return;
                case 18:
                    a.Passing = val;
                    if (isGkList) a.GkPassing = val;
                    return;
                case 19: a.PenaltyTaking = val; return;
                case 20: a.FreeKickTaking = val; return;
                case 21: a.Tackling = val; return;
                case 22: a.Technique = val; return;
                case 23:
                    a.FirstTouch = val;
                    if (isGkList) a.GkFirstTouch = val;
                    return;
                case 24: a.Corners = val; return;

                // Mental (25..38)
                case 25: a.Aggression = val; return;
                case 26: a.Anticipation = val; return;
                case 27: a.Bravery = val; return;
                case 28: a.Vision = val; return;
                case 29: a.Decisions = val; return;
                case 30: a.Determination = val; return;
                case 31: a.Flair = val; return;
                case 32: a.Leadership = val; return;
                case 33: a.OffTheBall = val; return;
                case 34: a.Positioning = val; return;
                case 35: a.Teamwork = val; return;
                case 36: a.WorkRate = val; return;
                case 37: a.Composure = val; return;
                case 38: a.Concentration = val; return;

                // Physical (39..46)
                case 39: a.Acceleration = val; return;
                case 40: a.Agility = val; return;
                case 41: a.Balance = val; return;
                case 42: a.Pace = val; return;
                case 43: a.Stamina = val; return;
                case 44: a.Strength = val; return;
                case 45: a.JumpingReach = val; return;
                case 46: a.NaturalFitness = val; return;
            }

            // Fallback for Communication / any extra GK attribute ID > 46
            string low = (name ?? "").ToLowerInvariant();
            if (low.Contains("交流") || low.Contains("沟通") || low.Contains("communicat"))
            {
                a.Communication = val;
                return;
            }
            if (low.Contains("预判") || low.Contains("anticipat")) { a.Anticipation = val; return; }
            if (low.Contains("镇定") || low.Contains("composur")) { a.Composure = val; return; }

            if (LoggedUnknownAttrIds.Add(id))
            {
                Plugin.Logger?.LogInfo($"[SquadReader] Observed extra attribute ID={id} Name='{name}' Val={val} (isGk={isGkList})");
            }
        }

        private static bool TryGetRecValue(SI.Core.Record rec, uint key, out TypedValue val)
        {
            val = null;
            if (rec == null) return false;
            try
            {
                var en = rec.GetEnumerator();
                while (en.MoveNext())
                {
                    if (en.Current.Key == key)
                    {
                        val = en.Current.Value;
                        return val != null && !val.IsNull;
                    }
                }
            }
            catch { }
            return false;
        }

        private static List<SI.Core.Record> ExtractRecords(TypedValue tv)
        {
            var list = new List<SI.Core.Record>();
            if (tv == null || tv.IsNull) return list;
            try
            {
                var obj = tv.Get();
                if (obj == null) return list;

                var tvList = obj.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                if (tvList != null)
                {
                    for (int i = 0; i < tvList.Count; i++)
                    {
                        var r = tvList[i]?.Get()?.TryCast<SI.Core.Record>();
                        if (r != null) list.Add(r);
                    }
                    return list;
                }

                var ienum = obj.TryCast<Il2CppSystem.Collections.IEnumerable>();
                if (ienum != null)
                {
                    var en = ienum.GetEnumerator();
                    while (en.MoveNext())
                    {
                        var item = en.Current;
                        if (item == null) continue;
                        var itemTv = item.TryCast<TypedValue>();
                        var r = itemTv != null ? itemTv.Get()?.TryCast<SI.Core.Record>() : item.TryCast<SI.Core.Record>();
                        if (r != null) list.Add(r);
                    }
                }
            }
            catch { }
            return list;
        }
    }
}
