using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FM.GamePlugin;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    internal sealed class ScannedLoanOffer
    {
        public int PlayerUid;
        public int ClubUid;
        public int OfferIndex;
        public int OfferingTeamUid;
        public string OfferType;
        public string Duration;
        public string PlayingTime;
        public string Options1;
        public string Options2;
        public string Fee1;
        public string Fee2;
        public bool CanAccept;
        public bool CanReject;
        public int Score;
        public string ScoreReason;
    }

    /// <summary>
    /// Module C: Smart Loan Manager
    /// 1. Auto-Zero Loan Terms: when offering a player for Loan via TransferRoom, automatically sets
    ///    Playing/Unused Monthly Fee = £0 and Playing/Unused Wage % = 0% so lower-tier clubs actually bid!
    /// 2. Smart Loan Offer Scoring & Approval: scans incoming loan offers (ignoring wage % and fees!),
    ///    scores strictly on Promised Playing Time + Duration + Cup Eligibility + Recall Clause,
    ///    and accepts top offers while rejecting garbage offers.
    /// </summary>
    internal static class LoanManager
    {
        private static readonly string ConfigPath = @"d:\gemini\mods\fm27\FM27Assistant\loan_config.txt";

        public static bool AutoZeroTermsEnabled = true;
        public static bool AutoApproveEnabled = false;
        public static bool AllowFringeIfOnlyOption = true; // If all offers are Fringe, still accept best so player gets games!
        public static int MaxOffersToAcceptPerPlayer = 2;

        public static readonly List<ScannedLoanOffer> LastScannedOffers = new List<ScannedLoanOffer>();
        public static string Status = "Ready. Open Transfer Activity or offer a player for Loan.";

        private static float _nextAutoScanTime = 0f;
        private static readonly Dictionary<int, bool> ProcessedOfferIndices = new Dictionary<int, bool>();
        private static int _lastToesId = 0;

        public static void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                foreach (var raw in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0 || line.StartsWith("#")) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "AutoZeroTerms") bool.TryParse(v, out AutoZeroTermsEnabled);
                    else if (k == "AutoApprove") bool.TryParse(v, out AutoApproveEnabled);
                    else if (k == "AllowFringe") bool.TryParse(v, out AllowFringeIfOnlyOption);
                    else if (k == "MaxAccept" && int.TryParse(v, out int m)) MaxOffersToAcceptPerPlayer = Math.Clamp(m, 1, 4);
                }
            }
            catch { }
        }

        public static void SaveConfig()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# FM27Assistant Smart Loan Config");
                sb.AppendLine($"AutoZeroTerms={AutoZeroTermsEnabled}");
                sb.AppendLine($"AutoApprove={AutoApproveEnabled}");
                sb.AppendLine($"AllowFringe={AllowFringeIfOnlyOption}");
                sb.AppendLine($"MaxAccept={MaxOffersToAcceptPerPlayer}");
                File.WriteAllText(ConfigPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>
        /// Sniff active TOES (TransferOfferEditSession) ID from TransferOfferClause channels.
        /// </summary>
        public static void OnClauseChannelOpened(InteropReference r)
        {
            if (r == null) return;
            try
            {
                if (r.TryGetValue(FMProtocol.KeyToes, out int toes) && toes > 0)
                {
                    _lastToesId = toes;
                }
            }
            catch { }
        }

        /// <summary>
        /// Triggered when the user selects Loan (offerType == 3) in Offer to Clubs.
        /// Automatically zeros all 4 loan fee/wage clauses to £0 & 0%!
        /// </summary>
        public static void OnSelectOfferType(TypedValue data)
        {
            if (!AutoZeroTermsEnabled) return;
            if (!FMProtocol.TryExtractInt(data, out int offerType) || offerType != 3) return;

            // Slight delay (next scan finds open TransferOfferClause channels for this TOES)
            _pendingZeroAt = UnityEngine.Time.realtimeSinceStartup + 0.35f;
            Status = "Loan selected! Auto-zeroing fees & wages to 0%...";
        }

        private static float _pendingZeroAt = 0f;

        public static void ZeroCurrentLoanOfferTerms()
        {
            if (Plugin.LiveInterop == null || Plugin.SessionGuid <= 0)
            {
                Status = "Interop not ready.";
                return;
            }

            // Discover active TOES ID from currently open TransferOfferClause channels
            int toesId = _lastToesId;
            foreach (var kv in Plugin.OpenChannelMap)
            {
                var ci = kv.Value;
                if (!ci.RefName.StartsWith("TransferOfferClause:", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var pair in ci.PersistentId.Split(','))
                {
                    var p = pair.Split(':');
                    if (p.Length == 2 && uint.TryParse(p[0], out uint k) && k == FMProtocol.KeyToes && int.TryParse(p[1], out int v) && v > 0)
                    {
                        toesId = v;
                        break;
                    }
                }
                if (toesId > 0) break;
            }

            if (toesId <= 0)
            {
                Status = "Open 'Offer via TransferRoom -> Loan' first!";
                return;
            }

            try
            {
                var feeZero = FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("£0", 0));
                var pctZero = FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("0% (无)", 0));

                // 1. Playing Monthly Fee & Unused Monthly Fee -> £0
                var refLpmf = FMProtocol.BuildTransferOfferClauseRef(Plugin.SessionGuid, toesId, FMProtocol.ClausePlayingMonthlyFee);
                var refLdmf = FMProtocol.BuildTransferOfferClauseRef(Plugin.SessionGuid, toesId, FMProtocol.ClauseUnusedMonthlyFee);
                BindChannelClient.WriteProp(refLpmf, "TransferOfferClauseCashValue", feeZero);
                BindChannelClient.WriteProp(refLdmf, "TransferOfferClauseCashValue", feeZero);

                // 2. Playing Wage % & Unused Wage % -> 0%
                var refWge = FMProtocol.BuildTransferOfferClauseRef(Plugin.SessionGuid, toesId, FMProtocol.ClausePlayingWagePct);
                var refLdwp = FMProtocol.BuildTransferOfferClauseRef(Plugin.SessionGuid, toesId, FMProtocol.ClauseUnusedWagePct);
                Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxTransferOfferChangeClausePrimaryValue, refWge, pctZero);
                Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxTransferOfferChangeClausePrimaryValue, refLdwp, pctZero);

                Status = $"Zeroed Loan Terms (£0 / 0% wage) for TOES #{toesId}!";
                Plugin.Logger?.LogInfo($"[SmartLoan] {Status}");
            }
            catch (Exception ex)
            {
                Status = "Zero terms err: " + ex.Message;
                Plugin.Logger?.LogWarning($"[SmartLoan] {Status}");
            }
        }

        public static List<ScannedLoanOffer> ScanOpenLoanOffers()
        {
            LastScannedOffers.Clear();
            if (Plugin.LiveBindings == null) return LastScannedOffers;

            // Group open TransferActivityTransferOffer channels by OfferIndex
            var map = new Dictionary<int, ScannedLoanOffer>();

            foreach (var kv in Plugin.OpenChannelMap)
            {
                var ci = kv.Value;
                if (!ci.RefName.StartsWith("TransferActivityTransferOffer:", StringComparison.OrdinalIgnoreCase)) continue;

                int playerUid = 0, clubUid = 0, offerIdx = 0;
                foreach (var pair in ci.PersistentId.Split(','))
                {
                    var p = pair.Split(':');
                    if (p.Length != 2 || !uint.TryParse(p[0], out uint pk) || !int.TryParse(p[1], out int pv)) continue;
                    if (pk == FMProtocol.KeyPers) playerUid = pv;
                    else if (pk == FMProtocol.KeyClub) clubUid = pv;
                    else if (pk == FMProtocol.KeyIndx) offerIdx = pv;
                }
                if (offerIdx <= 0) continue;

                if (!map.TryGetValue(offerIdx, out var offer))
                {
                    offer = new ScannedLoanOffer
                    {
                        PlayerUid = playerUid,
                        ClubUid = clubUid,
                        OfferIndex = offerIdx
                    };
                    map[offerIdx] = offer;
                }

                try
                {
                    var bk = ci.BindKey;
                    if (!Plugin.LiveBindings.TryGetNode(ref bk, out var node) || node == null || node.Value == null || node.Value.IsNull)
                        continue;

                    var tv = node.Value;
                    if (ci.PropertyId == FMProtocol.PropTransferOfferTypeString)
                        offer.OfferType = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropCanAcceptOffer)
                        tv.TryGet<bool>(out offer.CanAccept);
                    else if (ci.PropertyId == FMProtocol.PropCanRejectOffer)
                        tv.TryGet<bool>(out offer.CanReject);
                    else if (ci.PropertyId == FMProtocol.PropOfferClauses1)
                        offer.Duration = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropOfferClauses2)
                        offer.PlayingTime = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropOfferOptions1)
                        offer.Options1 = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropOfferOptions2)
                        offer.Options2 = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropOfferFee1)
                        offer.Fee1 = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.PropOfferFee2)
                        offer.Fee2 = FMProtocol.CleanText(tv.AsString());
                    else if (ci.PropertyId == FMProtocol.KeyTeam)
                    {
                        var teamRef = FMProtocol.TryExtractInteropRef(tv);
                        if (teamRef != null) teamRef.TryGetValue(FMProtocol.KeyDref, out offer.OfferingTeamUid);
                    }
                }
                catch { }
            }

            foreach (var kv in map)
            {
                var o = kv.Value;
                string ot = (o.OfferType ?? "").ToLowerInvariant();
                bool isLoan = ot.Contains("租借") || ot.Contains("loan");
                if (!isLoan || !o.CanAccept) continue;

                ScoreOffer(o);
                LastScannedOffers.Add(o);
            }

            // Sort descending by Score
            LastScannedOffers.Sort((a, b) => b.Score.CompareTo(a.Score));
            Status = LastScannedOffers.Count > 0
                ? $"Found {LastScannedOffers.Count} active Loan offer(s)!"
                : "No open Loan offers found (open Transfer Activity).";
            return LastScannedOffers;
        }

        private static void ScoreOffer(ScannedLoanOffer o)
        {
            int score = 0;
            var reasons = new List<string>();

            string pt = (o.PlayingTime ?? "").ToLowerInvariant();
            if (pt.Contains("明星") || pt.Contains("重要") || pt.Contains("star") || pt.Contains("important"))
            {
                score += 100; reasons.Add("Key+100");
            }
            else if (pt.Contains("常规首发") || pt.Contains("主力") || pt.Contains("regular starter") || pt.Contains("first-team"))
            {
                score += 90; reasons.Add("Starter+90");
            }
            else if (pt.Contains("轮换") || pt.Contains("squad"))
            {
                score += 60; reasons.Add("Squad+60");
            }
            else if (pt.Contains("奇兵") || pt.Contains("替补") || pt.Contains("impact"))
            {
                score += 35; reasons.Add("Sub+35");
            }
            else if (pt.Contains("边缘") || pt.Contains("fringe"))
            {
                score += 15; reasons.Add("Fringe+15");
            }
            else if (pt.Contains("紧急") || pt.Contains("emergency"))
            {
                score -= 40; reasons.Add("Emerg-40");
            }
            else
            {
                score += 40; reasons.Add("Role+40");
            }

            string opt1 = (o.Options1 ?? "").ToLowerInvariant();
            if (opt1.Contains("可召回") || opt1.Contains("can be recalled"))
            {
                score += 15; reasons.Add("Recall+15");
            }

            string opt2 = (o.Options2 ?? "").ToLowerInvariant();
            if (opt2.Contains("参加杯赛") || opt2.Contains("cup"))
            {
                score += 10; reasons.Add("Cup+10");
            }

            string dur = (o.Duration ?? "").ToLowerInvariant();
            if (dur.Contains("赛季") || dur.Contains("10") || dur.Contains("11") || dur.Contains("12") || dur.Contains("season"))
            {
                score += 12; reasons.Add("FullSeason+12");
            }

            o.Score = score;
            o.ScoreReason = string.Join(" ", reasons);
        }

        public static void ApproveBestLoansNow()
        {
            if (Plugin.LiveInterop == null || Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0)
            {
                Status = "Interop not ready.";
                return;
            }

            var offers = ScanOpenLoanOffers();
            if (offers.Count == 0) return;

            // Group by PlayerUid
            var byPlayer = new Dictionary<int, List<ScannedLoanOffer>>();
            for (int i = 0; i < offers.Count; i++)
            {
                var o = offers[i];
                if (!byPlayer.TryGetValue(o.PlayerUid, out var list))
                {
                    list = new List<ScannedLoanOffer>();
                    byPlayer[o.PlayerUid] = list;
                }
                list.Add(o);
            }

            int accepted = 0;
            int rejected = 0;

            foreach (var kv in byPlayer)
            {
                var list = kv.Value;
                list.Sort((a, b) => b.Score.CompareTo(a.Score));

                int minThreshold = AllowFringeIfOnlyOption ? 10 : 50;
                int topScore = list[0].Score;

                int acceptedForPlayer = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    var o = list[i];
                    var offerRef = FMProtocol.BuildTransferActivityOfferRef(
                        Plugin.SessionGuid,
                        Plugin.HumanUid,
                        o.PlayerUid,
                        o.ClubUid > 0 ? o.ClubUid : Plugin.CurrentClubUid,
                        o.OfferIndex);

                    bool shouldAccept = acceptedForPlayer < MaxOffersToAcceptPerPlayer &&
                                        o.Score >= minThreshold &&
                                        (topScore - o.Score <= 25);

                    if (shouldAccept)
                    {
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxTransferCentreResponseAccept,
                            offerRef,
                            TypedValue.Null);
                        ProcessedOfferIndices[o.OfferIndex] = true;
                        acceptedForPlayer++;
                        accepted++;
                        Plugin.Logger?.LogInfo($"[SmartLoan] ACCEPT Offer #{o.OfferIndex} for Player {o.PlayerUid} (Score={o.Score}: {o.ScoreReason}, Role={o.PlayingTime})");
                    }
                    else if (o.CanReject)
                    {
                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxTransferCentreResponseCancelReject,
                            offerRef,
                            TypedValue.Null);
                        ProcessedOfferIndices[o.OfferIndex] = true;
                        rejected++;
                        Plugin.Logger?.LogInfo($"[SmartLoan] REJECT Offer #{o.OfferIndex} for Player {o.PlayerUid} (Score={o.Score}, Role={o.PlayingTime})");
                    }
                }
            }

            Status = $"Smart Loan done: Accepted {accepted}, Rejected {rejected}!";
        }

        public static void Tick(float now)
        {
            if (_pendingZeroAt > 0f && now >= _pendingZeroAt)
            {
                _pendingZeroAt = 0f;
                ZeroCurrentLoanOfferTerms();
            }

            if (AutoApproveEnabled && now >= _nextAutoScanTime)
            {
                _nextAutoScanTime = now + 3.0f;
                var offers = ScanOpenLoanOffers();
                bool hasUnprocessed = false;
                for (int i = 0; i < offers.Count; i++)
                {
                    if (!ProcessedOfferIndices.ContainsKey(offers[i].OfferIndex))
                    {
                        hasUnprocessed = true;
                        break;
                    }
                }
                if (hasUnprocessed)
                {
                    ApproveBestLoansNow();
                }
            }
        }
    }
}
