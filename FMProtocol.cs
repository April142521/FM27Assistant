using System;
using System.Collections.Generic;
using System.Text;
using FM.GamePlugin;
using FM.UI;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    internal static class FMProtocol
    {
        // FourCC / PropertyID constants verified from FM27 live traffic
        public const uint KeySubIndex = 825241632; // '100 '
        public const uint KeyRefType = 825307168;  // '110 '
        public const uint KeyGuid = 1198877028;    // 'Guid'
        public const uint KeyHhum = 1214805357;    // 'Hhum'
        public const uint KeyTeam = 1415930221;    // 'Team'
        public const uint KeyDref = 1685218662;    // 'dref' (DatabaseReferenceField)
        public const uint KeyDbrc = 1145205347;    // 'DBrc' (Editor target record UID)
        public const uint KeyEsid = 1702062436;    // 'esid' (Edit session ID)
        public const uint KeyPbpy = 1348620377;    // 'PbPY' (PlayedBy Human UID)
        public const uint KeyPers = 1348825715;    // 'Pers' (Target Person UID)
        public const uint KeyIyrz = 1769566810;    // 'iyrZ' (Target Team UID in IGEMovePerson)
        public const uint KeyClub = 1668052322;    // 'club' (Club UID)
        public const uint KeyIndx = 1768842360;    // 'indx' (Offer index)

        // TransferOfferClause keys
        public const uint KeyClex = 1131177336;    // 'Clex'
        public const uint KeyClix = 1131178360;    // 'Clix'
        public const uint KeyClsi = 1131180905;    // 'Clsi'
        public const uint KeyToes = 1414481235;    // 'TOES'
        public const int ClausePlayingMonthlyFee = 1817201990; // 'lPMF'
        public const int ClauseUnusedMonthlyFee = 1816415558;  // 'lDMF'
        public const int ClausePlayingWagePct = 2003264805;    // 'wge%'
        public const int ClauseUnusedWagePct = 1816418128;     // 'lDWP'

        // RefType IDs ('110 ')
        public const int RefTypeCalendar = 9;
        public const int RefTypeCustomSchedule = 26;
        public const int RefTypePerson = 28;
        public const int RefTypeEditor = 42;
        public const int RefTypeEditorField = 43;
        public const int RefTypeGame = 54;
        public const int RefTypeIgeMovePerson = 57;
        public const int RefTypeTeamTactic = 126;
        public const int RefTypeTransferActivity = 131;
        public const int RefTypeTransferOffer = 134;
        public const int RefTypeTransferOfferClause = 136;
        public const int RefTypeTransferOfferEditSession = 137;

        // Training Schedule Confirm DynamicReference keys
        public const uint PropDate = 1131498817;
        public const uint PropGeneralTrainingHumanControlled = 1832409396;
        public const uint PropApplyScheduleToPreSeason = 1698255955;
        public const uint PropEventData = 1702257780;
        public const uint PropValu = 1986096245;
        public const uint PropNplz = 1313885274;
        public const uint PropType = 1954115685;
        public const uint PropPusc = 1886745411;
        public const uint PropTstp = 1953723504;
        public const uint PropTsMW = 1953713495;
        public const uint PropTsVI = 1953715785;
        public const uint PropUniqueId = 1970170212;
        public const uint PropTsde = 1953719397;

        // IGE Move Person / Editor keys
        public const uint PropSelectedJob = 1500739907;
        public const uint PropDisplayValue = 1903577654;
        public const uint PropPropertyValue = 1886680684;
        public const uint PropTtea = 1416914273;
        public const uint PropPcjo = 1348692591;
        public const uint PropId = 1768169504;
        public const uint PropTarget = 1851878759;
        public const uint PropIdleTime = 1768189044;
        public const uint PropName = 1851878757;
        public const uint PropMaxValue = 1298233430;
        public const uint PropMinValue = 1298755158;
        public const uint PropIsReadOnly = 1666742905;

        // Transfer Offer keys
        public const uint PropTransferOfferClauseCashValue = 1128493942;
        public const uint PropTransferOfferTypeString = 862744900;
        public const uint PropCanAcceptOffer = 2002409581;
        public const uint PropCanRejectOffer = 1666282339;
        public const uint PropOfferClauses1 = 2050519622; // Duration
        public const uint PropOfferClauses2 = 895627599;  // Playing time role
        public const uint PropOfferOptions1 = 828012395;  // Recallable / non-terminable
        public const uint PropOfferOptions2 = 1466315601; // Cup eligibility
        public const uint PropOfferFee1 = 1515155529;
        public const uint PropOfferFee2 = 1181767032;
        public const uint PropGameCurrentManager = 1195603277;
        public const uint PropGameCurrentManagerClubTeam = 1129145204;

        // Instant Result / Team Tactic keys
        public const uint KeyTacticSlot = 1651271022;
        public const uint PropUsingInstantResult = 1345411444;
        public const uint PropTeamSelectionCancelled = 1815177573;

        // Squad / Player Attribute & Status keys (verified from Stage 0 FM27 live dumps)
        public const uint PropAttrValues = 1112556614;          // 'BPDF' AttributeValues
        public const uint PropAttrTypeInfo = 1095398731;        // 'AJuK' AttributeTypeInfo
        public const uint PropAttrMaxValue = 829967672;         // '1xM8' AttributeMaxValue
        public const uint PropAttrMinValue = 1147566661;        // 'DfzE' AttributeMinValue
        public const uint PropPosition = 1349481321;            // 'Posi' Position (PositionMask)
        public const uint PropLeftFootedness = 842276896;       // '24  ' LeftFootedness
        public const uint PropRightFootedness = 842211360;      // '23  ' RightFootedness
        public const uint PropInjuryIsActive = 896234295;       // '5ks7' IsActive
        public const uint PropInjuryDurationDays = 2054384718;  // 'zslN' InjuryDurationDays
        public const uint PropInjuryReturnDays = 1682534758;    // 'dIqf' InjuryReturnDays
        public const uint PropStatusFlag = 842298983;           // '24vg' StatusFlag
        public const uint PropStatusTitleShort = 1850366520;    // 'nJZ8' StatusTitleShort
        public const uint PropStatusTitleFull = 1328765549;     // 'O3Zm' StatusTitleFull
        public const uint PropIneligibilityReason = 1264677706; // 'KasJ' IneligibilityReason

        // TeamTactic slot & phase keys (verified from TacticalPositionsCombined)
        public const uint PropIpPosition = 1835167823;          // 'mbpO' IPPosition
        public const uint PropIpRole = 1836210208;              // 'mrX ' IPRole
        public const uint PropOopPosition = 927294289;          // '7EcQ' OOPPosition
        public const uint PropOopRole = 1668237639;             // 'coIG' OOPRole
        public const uint PropIsGoalkeeper = 1735158640;        // 'glkp' IsGoalkeeper
        public const uint PropIsInPossession = 1265792339;      // 'KruS' IsInPossession
        public const uint PropTeamSelectionIndex = 1414752632;  // 'TSix' TeamSelectionIndex
        public const uint PropPerson = 1885696627;              // 'pers' Person
        public const uint PropPlayer = 1886157170;              // 'plyr' Player

        // EventFmxSwapPlayers (21) drag/drop record keys (verified from live FM27 Tactics dropdown capture)
        public const uint PropDragData = 929121399;             // '7aDw' DragData
        public const uint PropDropData = 944851554;             // '8QJb' DropData
        public const uint PropDragDropExtraData1 = 1769491558;  // 'ixLf' DragDropExtraData1 (InPossession bool)
        public const uint PropDragDropExtraData2 = 857762170;   // '3 iz' DragDropExtraData2 (TeamSelectionIndex int)
        public const uint PropDragDropExtraData3 = 877999731;   // '4U6s' DragDropExtraData3 (bool false)

        public static TypedValue DynInt(int v)
        {
            var dn = DynamicNumber.Create(v);
            return TypedValue.CreateValueType(dn);
        }

        public static TypedValue DynUInt(uint v)
        {
            var dn = DynamicNumber.Create<uint>(v);
            return TypedValue.CreateValueType(dn);
        }

        public static TypedValue DynULong(ulong v)
        {
            var dn = DynamicNumber.Create<ulong>(v);
            return TypedValue.CreateValueType(dn);
        }

        public static TypedValue DynBool(bool v) => TypedValue.Create(v);
        public static TypedValue DynStr(string s) => TypedValue.Create(s ?? "");
        public static TypedValue DynRef(DynamicReference dr) => TypedValue.Create(dr);
        public static TypedValue DynRecord(SI.Core.Record rec) => TypedValue.Create(rec);
        public static TypedValue DynGameDate(GameDate gd) => TypedValue.CreateValueType(gd);
        public static TypedValue DynInteropRef(InteropReference r) => TypedValue.Create(r);

        /// <summary>
        /// Builds the exact nested SI.Core.Record payload for EventFmxSwapPlayers (21)
        /// captured when selecting a player into a Starting XI slot from FM27's Tactics dropdown.
        /// </summary>
        public static TypedValue BuildSwapPlayerIntoSlotPayload(
            PersonReference personRef,
            int currentPlayerTsIdx,
            uint targetIpPosMask,
            int targetLiveSlotIdx,
            bool includeNegativeSourceIdx = false)
        {
            var drag = new SI.Core.Record();
            drag[PropDragData] = DynInteropRef(personRef);
            drag[PropDragDropExtraData1] = DynBool(true);
            drag[PropDragDropExtraData3] = DynBool(false);
            if (currentPlayerTsIdx >= 0 || includeNegativeSourceIdx)
                drag[PropDragDropExtraData2] = DynInt(currentPlayerTsIdx);

            var drop = new SI.Core.Record();
            drop[PropDropData] = DynUInt(targetIpPosMask);
            drop[PropDragDropExtraData1] = DynBool(true);
            drop[PropDragDropExtraData2] = DynInt(targetLiveSlotIdx);

            var root = new SI.Core.Record();
            root[PropDragData] = DynRecord(drag);
            root[PropDropData] = DynRecord(drop);
            return DynRecord(root);
        }

        public static PersonReference BuildPersonRef(int sessionGuid, int personUid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypePerson));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyDref, personUid));
            return new PersonReference(pairs);
        }

        public static ClubReference BuildClubRef(int sessionGuid, int clubUid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypePerson)); // DB record refType=28
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyDref, clubUid));
            return new ClubReference(pairs);
        }

        public static TeamReference BuildTeamRef(int sessionGuid, int teamUid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypePerson)); // DB record refType=28
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyDref, teamUid));
            return new TeamReference(pairs);
        }

        public static CalendarReference BuildCalendarRef(int sessionGuid, int humanUid, int teamUid, int subIndex = 1)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeySubIndex, subIndex));
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeCalendar));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyHhum, humanUid));
            pairs.Add(new InteropReference.Pair(KeyTeam, teamUid));
            return new CalendarReference(pairs);
        }

        public static IGEMovePersonReference BuildIgeMovePersonRef(int sessionGuid, int humanUid, int staffUid, int targetTeamUid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeIgeMovePerson));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyPbpy, humanUid));
            pairs.Add(new InteropReference.Pair(KeyPers, staffUid));
            pairs.Add(new InteropReference.Pair(KeyIyrz, targetTeamUid));
            return new IGEMovePersonReference(pairs);
        }

        public static EditorReference BuildEditorRef(int sessionGuid, int dbRecordUid, int esid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeEditor));
            pairs.Add(new InteropReference.Pair(KeyDbrc, dbRecordUid));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyEsid, esid));
            return new EditorReference(pairs);
        }

        public static EditorFieldReference BuildEditorFieldRef(int sessionGuid, int dbRecordUid, int esid, params int[] pathIndices)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            for (int i = 0; i < pathIndices.Length; i++)
            {
                pairs.Add(new InteropReference.Pair((uint)i, pathIndices[i]));
            }
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeEditorField));
            pairs.Add(new InteropReference.Pair(KeyDbrc, dbRecordUid));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyEsid, esid));
            return new EditorFieldReference(pairs);
        }

        public static TransferOfferClauseReference BuildTransferOfferClauseRef(int sessionGuid, int toesId, int clauseSubId)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeTransferOfferClause));
            pairs.Add(new InteropReference.Pair(KeyClex, 0));
            pairs.Add(new InteropReference.Pair(KeyClix, -1));
            pairs.Add(new InteropReference.Pair(KeyClsi, clauseSubId));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyToes, toesId));
            return new TransferOfferClauseReference(pairs);
        }

        public static TransferActivityTransferOfferReference BuildTransferActivityOfferRef(int sessionGuid, int humanUid, int playerUid, int clubUid, int offerIndex)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeTransferOffer));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyPbpy, humanUid));
            pairs.Add(new InteropReference.Pair(KeyPers, playerUid));
            pairs.Add(new InteropReference.Pair(KeyClub, clubUid));
            pairs.Add(new InteropReference.Pair(KeyIndx, offerIndex));
            return new TransferActivityTransferOfferReference(pairs);
        }

        public static TeamTacticReference BuildTeamTacticRef(int sessionGuid, int teamUid, int tacticSlot = 1)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypeTeamTactic));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyTacticSlot, tacticSlot));
            pairs.Add(new InteropReference.Pair(KeyDref, teamUid));
            return new TeamTacticReference(pairs);
        }

        public static DynamicReference BuildConfirmTeamSelectionPayload(bool usingInstantResult, bool cancelled = false)
        {
            var dr = new DynamicReference();
            dr[PropUsingInstantResult] = DynBool(usingInstantResult);
            dr[PropTeamSelectionCancelled] = DynBool(cancelled);
            return dr;
        }

        public static DynamicReference BuildDisplayPropValue(string display, int propValue)
        {
            var dr = new DynamicReference();
            dr[PropDisplayValue] = DynStr(display);
            dr[PropPropertyValue] = DynInt(propValue);
            return dr;
        }

        public static DynamicReference BuildApplyTrainingSchedulePayload(GameDate weekMonday, int scheduleUniqueId, bool isCustom = true)
        {
            var nplz = new DynamicReference();
            nplz[KeyDref] = DynInt(-8388609);

            var humanCtrl = new DynamicReference();
            humanCtrl[PropValu] = DynBool(true);
            humanCtrl[PropNplz] = DynRef(nplz);

            var evtData = new DynamicReference();
            evtData[PropType] = DynInt(0);
            evtData[PropPusc] = DynBool(isCustom);
            evtData[PropTstp] = DynInt(0);
            evtData[PropTsMW] = DynInt(0);
            evtData[PropTsVI] = DynInt(0);
            evtData[PropUniqueId] = DynInt(scheduleUniqueId);
            evtData[PropTsde] = DynStr("");

            var payload = new DynamicReference();
            payload[PropDate] = DynGameDate(weekMonday);
            payload[PropGeneralTrainingHumanControlled] = DynRef(humanCtrl);
            payload[PropApplyScheduleToPreSeason] = TypedValue.Null;
            payload[PropEventData] = DynRef(evtData);
            return payload;
        }

        public static DynamicReference BuildMoveToTeamConfirmPayload(IGEMovePersonReference moveRef, int targetTeamUid, int jobId)
        {
            var ttea = new DynamicReference();
            ttea[KeyDref] = DynInt(targetTeamUid);

            var payload = new DynamicReference();
            payload[PropTtea] = DynRef(ttea);
            payload[PropPcjo] = DynInt(jobId);
            payload[PropId] = DynStr("MoveToTeam");
            payload[PropTarget] = DynInteropRef(moveRef);
            return payload;
        }

        public static string FourCC(uint id)
        {
            try
            {
                byte b0 = (byte)((id >> 24) & 0xFF);
                byte b1 = (byte)((id >> 16) & 0xFF);
                byte b2 = (byte)((id >> 8) & 0xFF);
                byte b3 = (byte)(id & 0xFF);
                if (b0 >= 32 && b0 < 127 && b1 >= 32 && b1 < 127 && b2 >= 32 && b2 < 127 && b3 >= 32 && b3 < 127)
                {
                    return new string(new[] { (char)b0, (char)b1, (char)b2, (char)b3 });
                }
            }
            catch { }
            return null;
        }

        public static string DescribeKey(uint k)
        {
            string propName = "";
            try { propName = new PropertyID(k).ToString(); } catch { }
            string fcc = FourCC(k);
            if (!string.IsNullOrEmpty(propName) && propName != k.ToString())
                return fcc != null ? $"{propName}['{fcc}']" : propName;
            return fcc != null ? $"'{fcc}'({k})" : k.ToString();
        }

        public static string SafePid(InteropReference r)
        {
            if (r == null) return "<null>";
            try { return r.GetPersistentIdentity() ?? "<empty>"; }
            catch { return "<pid-err>"; }
        }

        public static string DescribeRef(InteropReference r)
        {
            if (r == null) return "<null>";
            try { return $"{r.ID} [pid={SafePid(r)}]"; }
            catch (Exception ex) { return $"<ref-err:{ex.Message}>"; }
        }

        public static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\u200B", "").Trim();
        }

        /// <summary>
        /// Strips FM27's encoded entity-link wrapper ("\u0001<base64>\u0002<DisplayName>\u0001")
        /// as well as space-delimited base64 prefixes and zero-width spaces.
        /// </summary>
        public static string CleanDisplayName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Replace("\u200B", "");

            // Primary FM27 format: \u0001<base64>\u0002<DisplayName>\u0001
            int stx = s.IndexOf('\u0002');
            if (stx >= 0 && stx < s.Length - 1)
            {
                s = s.Substring(stx + 1);
            }
            s = s.Replace("\u0001", "").Replace("\u0002", "").Trim();

            // Fallback space-delimited base64 prefix
            int sp = s.IndexOf(' ');
            if (sp >= 24 && sp < s.Length - 1)
            {
                bool looksBase64 = true;
                for (int i = 0; i < sp; i++)
                {
                    char c = s[i];
                    bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/' || c == '=';
                    if (!ok) { looksBase64 = false; break; }
                }
                if (looksBase64)
                    return s.Substring(sp + 1).Trim();
            }
            return s;
        }

        public static string DescribeRecord(SI.Core.Record rec, string typeName, int depth)
        {
            var sb = new StringBuilder();
            sb.Append(typeName).Append('{');
            int count = 0;
            var en = rec.GetEnumerator();
            while (en.MoveNext())
            {
                if (count > 0) sb.Append(", ");
                if (count >= 25) { sb.Append($"...+{rec.Count - count}"); break; }
                var kv = en.Current;
                sb.Append(DescribeKey(kv.Key)).Append('=').Append(DescribeTypedValue(kv.Value, depth + 1));
                count++;
            }
            sb.Append('}');
            return sb.ToString();
        }

        public static string DescribeTypedValue(TypedValue tv, int depth = 0)
        {
            if (tv == null) return "<null>";
            if (depth > 3) return "<max-depth>";
            try
            {
                if (tv.IsNull) return "<Null>";
                string typeName = tv.DataType != null ? tv.DataType.Name : "?";

                var obj = tv.Get();
                if (obj != null)
                {
                    var rec = obj.TryCast<SI.Core.Record>();
                    if (rec != null)
                        return DescribeRecord(rec, typeName, depth);

                    var iref = obj.TryCast<InteropReference>();
                    if (iref != null)
                        return $"InteropRef({iref.ID} | pid={SafePid(iref)})";

                    var list = obj.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                    if (list != null)
                    {
                        var sb = new StringBuilder();
                        sb.Append($"List[{list.Count}][");
                        int lim = Math.Min(list.Count, 12);
                        for (int i = 0; i < lim; i++)
                        {
                            if (i > 0) sb.Append(", ");
                            sb.Append(DescribeTypedValue(list[i], depth + 1));
                        }
                        if (list.Count > lim) sb.Append($", ...+{list.Count - lim}");
                        sb.Append(']');
                        return sb.ToString();
                    }

                    if (typeName != "String")
                    {
                        var ienum = obj.TryCast<Il2CppSystem.Collections.IEnumerable>();
                        if (ienum != null)
                        {
                            var sb = new StringBuilder();
                            sb.Append($"{typeName}[");
                            var en = ienum.GetEnumerator();
                            int count = 0;
                            while (en.MoveNext())
                            {
                                if (count > 0) sb.Append(", ");
                                if (count >= 12) { sb.Append("..."); break; }
                                var item = en.Current;
                                if (item == null) sb.Append("<null>");
                                else
                                {
                                    var itemTv = item.TryCast<TypedValue>();
                                    if (itemTv != null) sb.Append(DescribeTypedValue(itemTv, depth + 1));
                                    else
                                    {
                                        var itemRec = item.TryCast<SI.Core.Record>();
                                        if (itemRec != null) sb.Append(DescribeRecord(itemRec, item.GetIl2CppType().Name, depth + 1));
                                        else
                                        {
                                            var itemRef = item.TryCast<InteropReference>();
                                            if (itemRef != null) sb.Append($"InteropRef({itemRef.ID}|pid={SafePid(itemRef)})");
                                            else sb.Append(item.ToString());
                                        }
                                    }
                                }
                                count++;
                            }
                            sb.Append(']');
                            return sb.ToString();
                        }
                    }
                }

                string valStr = "";
                try { valStr = tv.AsString(); } catch { }
                if (string.IsNullOrEmpty(valStr) && obj != null)
                {
                    try { valStr = obj.ToString(); } catch { }
                }
                if (valStr != null && valStr.Length > 220)
                    valStr = valStr.Substring(0, 220) + "...";
                return $"{typeName}({valStr})";
            }
            catch (Exception ex)
            {
                return $"<err:{ex.Message}>";
            }
        }

        public static bool TryExtractInt(TypedValue tv, out int result)
        {
            result = 0;
            if (tv == null || tv.IsNull) return false;
            try { if (tv.TryGet<int>(out int iv)) { result = iv; return true; } } catch { }
            try { if (tv.TryGet<DynamicNumber>(out var dn)) { result = (int)dn; return true; } } catch { }
            try { if (int.TryParse(CleanText(tv.AsString()), out int parsed)) { result = parsed; return true; } } catch { }
            return false;
        }

        public static bool TryExtractULong(TypedValue tv, out ulong result)
        {
            result = 0;
            if (tv == null || tv.IsNull) return false;
            try { if (tv.TryGet<ulong>(out ulong uv)) { result = uv; return true; } } catch { }
            try { if (tv.TryGet<long>(out long lv) && lv >= 0) { result = (ulong)lv; return true; } } catch { }
            try { if (tv.TryGet<DynamicNumber>(out var dn)) { result = (ulong)dn; return true; } } catch { }
            try { if (ulong.TryParse(CleanText(tv.AsString()), out ulong parsed)) { result = parsed; return true; } } catch { }
            return false;
        }

        public static bool TryExtractBool(TypedValue tv, out bool result)
        {
            result = false;
            if (tv == null || tv.IsNull) return false;
            try { if (tv.TryGet<bool>(out bool bv)) { result = bv; return true; } } catch { }
            try { if (bool.TryParse(CleanText(tv.AsString()), out bool parsed)) { result = parsed; return true; } } catch { }
            return false;
        }

        public static string TryExtractString(TypedValue tv)
        {
            if (tv == null || tv.IsNull) return "";
            try { return CleanText(tv.AsString()); }
            catch { return ""; }
        }

        /// <summary>
        /// Introspects FM27's live TeamTacticReference properties and required ContextIDs to disk.
        /// Eliminates guesswork for contextualized tactic writes (PositionRole, Formation, TeamInstructions).
        /// </summary>
        public static void DumpTeamTacticSchema(string outputPath)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"=== FM27 TeamTacticReference Live Schema ({System.DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
                var props = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                TeamTacticReference.GetPropertiesInternal(props);
                sb.AppendLine($"Total properties: {props.Count}");

                for (int i = 0; i < props.Count; i++)
                {
                    var p = props[i];
                    var kind = TeamTacticReference.GetPropertyTypeInternal(p.ID);
                    var ctxs = new Il2CppSystem.Collections.Generic.List<ContextID>();
                    TeamTacticReference.GetContextsInternal(p.ID, ctxs);

                    var ctxNames = new List<string>();
                    for (int c = 0; c < ctxs.Count; c++)
                        ctxNames.Add(ctxs[c].ToString());

                    string typeName = kind.Type != null ? kind.Type.Name : kind.Reference.ToString();
                    string ctxStr = ctxNames.Count > 0 ? $" | Contexts=[{string.Join(", ", ctxNames)}]" : "";
                    sb.AppendLine($"  {p} (id={p.ID}) | Kind={kind.Kind} List={kind.IsList} Type={typeName}{ctxStr}");
                }

                System.IO.File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
                Plugin.Logger?.LogInfo($"[FMProtocol] Dumped TeamTactic schema ({props.Count} props) -> {outputPath}");
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[FMProtocol] DumpTeamTacticSchema err: {ex.Message}");
            }
        }

        public static bool TryExtractGameDate(TypedValue tv, out GameDate gd)
        {
            gd = default;
            if (tv == null || tv.IsNull) return false;
            try
            {
                if (tv.TryGet<GameDate>(out var val))
                {
                    gd = val;
                    return gd.m_packedDate != 0;
                }
            }
            catch { }
            return false;
        }

        public static InteropReference TryExtractInteropRef(TypedValue tv)
        {
            if (tv == null || tv.IsNull) return null;
            try { return tv.Get()?.TryCast<InteropReference>(); }
            catch { return null; }
        }

        public static List<InteropReference> ExtractInteropRefList(TypedValue tv)
        {
            var res = new List<InteropReference>();
            if (tv == null || tv.IsNull) return res;
            try
            {
                var obj = tv.Get();
                if (obj == null) return res;
                var list = obj.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var r = TryExtractInteropRef(list[i]);
                        if (r != null) res.Add(r);
                    }
                    return res;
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
                        var r = itemTv != null ? TryExtractInteropRef(itemTv) : item.TryCast<InteropReference>();
                        if (r != null) res.Add(r);
                    }
                }
            }
            catch { }
            return res;
        }
    }
}
