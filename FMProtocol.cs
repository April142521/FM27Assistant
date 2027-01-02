using System;
using System.Collections.Generic;
using FM.GamePlugin;
using FM.UI;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace FM27TrainingScheduler
{
    internal static class FMProtocol
    {
        // FourCC / Reference keys
        public const uint KeySubIndex = 825241632; // '100 '
        public const uint KeyRefType = 825307168;  // '110 '
        public const uint KeyGuid = 1198877028;    // 'Guid'
        public const uint KeyHhum = 1214805357;    // 'Hhum'
        public const uint KeyTeam = 1415930221;    // 'Team'
        public const uint KeyDref = 1685218662;    // 'dref'

        // RefType IDs ('110 ')
        public const int RefTypeCalendar = 9;
        public const int RefTypePerson = 28;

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

        // Discovery & fixture keys
        public const uint PropIsCustomSchedule = 1682912877;
        public const uint PropFixture = 1464423249;
        public const uint PropFixtureDate = 1717859429;
        public const uint PropDisplayValue = 1903577654;
        public const uint PropPropertyValue = 1886680684;
        public const uint PropName = 1851878757;

        // GameReference authoritative manager/team properties
        public const uint PropGameCurrentManager = 1195603277;
        public const uint PropGameCurrentManagerClubTeam = 1129145204;

        public static TypedValue DynInt(int v)
        {
            var dn = DynamicNumber.Create(v);
            return TypedValue.CreateValueType(dn);
        }

        public static TypedValue DynBool(bool v) => TypedValue.Create(v);
        public static TypedValue DynStr(string s) => TypedValue.Create(s ?? "");
        public static TypedValue DynRef(DynamicReference dr) => TypedValue.Create(dr);
        public static TypedValue DynGameDate(GameDate gd) => TypedValue.CreateValueType(gd);
        public static TypedValue DynInteropRef(InteropReference r) => TypedValue.Create(r);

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
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypePerson));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyDref, clubUid));
            return new ClubReference(pairs);
        }

        public static TeamReference BuildTeamRef(int sessionGuid, int teamUid)
        {
            var pairs = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
            pairs.Add(new InteropReference.Pair(KeyRefType, RefTypePerson));
            pairs.Add(new InteropReference.Pair(KeyGuid, sessionGuid));
            pairs.Add(new InteropReference.Pair(KeyDref, teamUid));
            return new TeamReference(pairs);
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

        public static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\u200B", "").Trim();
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

        public static bool TryGetRecValue(SI.Core.Record rec, uint key, out TypedValue val)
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

        public static List<SI.Core.Record> ExtractRecords(TypedValue tv)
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
