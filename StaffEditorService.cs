using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FM.GamePlugin;
using FM.UI;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Automates official FM27 In-Game Editor (IGE) mutations for Core Staff members (v0.4.1):
    /// - Keeps person::Editor and section channels pinned open for the full edit job
    /// - Reads real GenericSections / ClubContractSections / StaffDetailsSections from EditorReference
    /// - Disables "Retire after current contract"
    /// - Adds Human Manager as Permanent Favoured Personnel (using NullReference.Instance + delayed confirm)
    /// - Walks ClubContractSections to set Weekly Wage = £0 and Contract Expiry = min(+10yr, MaxValue)
    /// - Walks StaffDetailsSections to max CA/PA=200, Coaching/GK/Mental/Medical/Scouting/Management=20,
    ///   Loyalty/Professionalism/etc.=20, Ambition/Controversy=1, and Reputations=100
    /// - Logs full field audit (including BEFORE -> AFTER readback) to dist\ige_field_map.txt
    /// </summary>
    internal static class StaffEditorService
    {
        private static readonly string MapDumpPath = Path.Combine(Plugin.LogDir, "ige_field_map.txt");

        private sealed class EditJob
        {
            public int StaffUid;
            public bool FullMaxAttributes;
            public Action<string> OnFinished;
            public InteropReference EditorRef;
            public int Esid;
            public readonly List<BindChannelClient.PinHandle> Pins = new List<BindChannelClient.PinHandle>();
            public int FieldsEdited;
            public int FieldsSkipped;
            public int FieldsAlreadyMax;
        }

        private static readonly ConcurrentQueue<EditJob> JobQueue = new ConcurrentQueue<EditJob>();
        private static bool _busy = false;
        private static bool _dumpedSchemas = false;
        private static readonly StringBuilder AuditLog = new StringBuilder();
        private static readonly List<string> ContainerPropNames = new List<string> { "Sections", "SegmentedSections", "Fields", "Rows" };

        public static bool IsBusy => _busy || JobQueue.Count > 0;
        public static string Status = "";

        public static void EnqueueMakeover(int staffUid, bool fullMaxAttributes, Action<string> onFinished = null)
        {
            if (staffUid <= 0) return;
            JobQueue.Enqueue(new EditJob
            {
                StaffUid = staffUid,
                FullMaxAttributes = fullMaxAttributes,
                OnFinished = onFinished
            });
            TryStartNext();
        }

        private static void DumpRefSchemasOnce()
        {
            if (_dumpedSchemas) return;
            _dumpedSchemas = true;
            try
            {
                AuditLog.AppendLine("=== Runtime Reference Schemas ===");

                var edProps = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                EditorReference.GetPropertiesInternal(edProps);
                var sb1 = new StringBuilder("  EditorReference props: ");
                for (int i = 0; i < edProps.Count; i++)
                {
                    if (i > 0) sb1.Append(", ");
                    sb1.Append(edProps[i].ToString());
                }
                AuditLog.AppendLine(sb1.ToString());

                var efProps = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                EditorFieldReference.GetPropertiesInternal(efProps);
                var sb2 = new StringBuilder("  EditorFieldReference props: ");
                for (int i = 0; i < efProps.Count; i++)
                {
                    if (i > 0) sb2.Append(", ");
                    string pname = efProps[i].ToString();
                    sb2.Append(pname);
                    int colon = pname.IndexOf(':');
                    string cleanProp = colon > 0 ? pname.Substring(0, colon) : pname;
                    if (cleanProp == "Sections" || cleanProp == "SegmentedSections" || cleanProp == "Fields" || cleanProp == "Rows")
                    {
                        if (!ContainerPropNames.Contains(cleanProp))
                            ContainerPropNames.Add(cleanProp);
                    }
                }
                AuditLog.AppendLine(sb2.ToString());
                AuditLog.AppendLine("  Auto-detected container props: " + string.Join(", ", ContainerPropNames));

                var pProps = new Il2CppSystem.Collections.Generic.List<PropertyID>();
                PersonReference.GetPropertiesInternal(pProps);
                var sb3 = new StringBuilder("  PersonReference club/team/contract props: ");
                int pCnt = 0;
                for (int i = 0; i < pProps.Count; i++)
                {
                    string pname = pProps[i].ToString();
                    string low = pname.ToLowerInvariant();
                    if (low == "club" || low == "team" || low.Contains("clubteam") || low.Contains("currentclub") || low.Contains("contractedclub") || low.Contains("mainclub") || low.Contains("employed") || low.Contains("job"))
                    {
                        if (pCnt++ > 0) sb3.Append(", ");
                        sb3.Append(pname);
                    }
                }
                AuditLog.AppendLine(sb3.ToString());
            }
            catch (Exception ex)
            {
                AuditLog.AppendLine($"  Schema dump err: {ex.Message}");
            }
        }

        private static void TryStartNext()
        {
            if (_busy || JobQueue.IsEmpty) return;
            if (PlayerGrowthManager.IsBusy)
            {
                BindChannelClient.Delay(0.5f, TryStartNext);
                return;
            }
            if (Plugin.LiveInterop == null || Plugin.LiveBindings == null || Plugin.SessionGuid <= 0 || Plugin.HumanUid <= 0)
            {
                Status = "Wait: Interop/Bindings/Session not ready.";
                while (JobQueue.TryDequeue(out _)) { }
                return;
            }

            if (!JobQueue.TryDequeue(out var job)) return;
            _busy = true;
            DumpRefSchemasOnce();

            Status = $"Opening IGE session for UID {job.StaffUid}...";
            Plugin.Logger?.LogInfo($"[StaffEditor] Starting {(job.FullMaxAttributes ? "FULL MAX" : "CONTRACT LOCK")} for UID {job.StaffUid}");

            var personRef = FMProtocol.BuildPersonRef(Plugin.SessionGuid, job.StaffUid);
            // PIN person :: Editor open until the entire job completes!
            var editorPin = BindChannelClient.OpenPinned(personRef, "Editor", tv =>
            {
                var editorRef = FMProtocol.TryExtractInteropRef(tv);
                if (editorRef == null)
                {
                    FinishJob(job, $"Failed: could not open Editor for UID {job.StaffUid} (IGE enabled?)");
                    return;
                }

                job.EditorRef = editorRef;
                editorRef.TryGetValue(FMProtocol.KeyEsid, out job.Esid);
                Plugin.Logger?.LogInfo($"[StaffEditor] Pinned EditorRef for UID {job.StaffUid}, esid={job.Esid}");
                AuditLog.AppendLine($"\r\n=== Staff UID {job.StaffUid} (esid={job.Esid}, {System.DateTime.Now:HH:mm:ss}) ===");

                // Refresh all IGE sections (EditorMode.AllSections = 6)
                Plugin.LiveInterop.SendEvent(
                    (uint)InteropEventIDs.EventFmxRefreshIgeProperties,
                    editorRef,
                    FMProtocol.DynInt(6));

                // Wait for game_plugin.dll to construct all section trees before reading them!
                BindChannelClient.Delay(0.40f, () => ReadRootSections(job, false));
            }, 3.5f);

            if (editorPin != null) job.Pins.Add(editorPin);
        }

        private static void ReadRootSections(EditJob job, bool retried)
        {
            Status = $"Loading IGE sections for UID {job.StaffUid}...";
            List<InteropReference> genericSecs = null;
            List<InteropReference> contractSecs = null;
            List<InteropReference> staffSecs = null;
            int left = 3;

            Action onRootsLoaded = () =>
            {
                left--;
                if (left > 0) return;

                int gCnt = genericSecs?.Count ?? 0;
                int cCnt = contractSecs?.Count ?? 0;
                int sCnt = staffSecs?.Count ?? 0;
                AuditLog.AppendLine($"  [Roots] Generic={gCnt}, ClubContract={cCnt}, StaffDetails={sCnt} (retried={retried})");

                // If StaffDetails or ClubContract didn't materialize on AllSections(6), trigger targeted refreshes once
                if (!retried && (sCnt == 0 || cCnt == 0))
                {
                    Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxRefreshIgeProperties, job.EditorRef, FMProtocol.DynInt(0)); // Generic
                    Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxRefreshIgeProperties, job.EditorRef, FMProtocol.DynInt(2)); // StaffDetails
                    Plugin.LiveInterop.SendEvent((uint)InteropEventIDs.EventFmxRefreshIgeProperties, job.EditorRef, FMProtocol.DynInt(4)); // ClubContract
                    BindChannelClient.Delay(0.45f, () => ReadRootSections(job, true));
                    return;
                }

                // Step 1: Generic sections (Retire=False + Add Human Manager to Favoured Personnel)
                ProcessGenericSections(job, genericSecs, () =>
                {
                    // Step 2: Club Contract sections (Wage=£0 + Expiry=+10yr)
                    ProcessContractSections(job, contractSecs, () =>
                    {
                        if (!job.FullMaxAttributes)
                        {
                            FinishJob(job, $"Locked contract/loyalty for UID {job.StaffUid} (edited={job.FieldsEdited})!");
                            return;
                        }

                        // Step 3: Staff Details sections (Attributes=20, CA/PA=200, Loyalty=20, Ambition=1, Reps=100)
                        var targets = (staffSecs != null && staffSecs.Count > 0)
                            ? staffSecs
                            : new List<InteropReference> { FMProtocol.BuildEditorFieldRef(Plugin.SessionGuid, job.StaffUid, job.Esid, 10) };

                        WalkList(job, targets, 0, 0, EditMode.StaffDetails, () =>
                        {
                            FinishJob(job, $"MAXED & LOCKED UID {job.StaffUid}: {job.FieldsEdited} edited, {job.FieldsAlreadyMax} already max!");
                        });
                    });
                });
            };

            var p1 = BindChannelClient.OpenPinned(job.EditorRef, "GenericSections", tv => { genericSecs = FMProtocol.ExtractInteropRefList(tv); onRootsLoaded(); }, 2.5f);
            var p2 = BindChannelClient.OpenPinned(job.EditorRef, "ClubContractSections", tv => { contractSecs = FMProtocol.ExtractInteropRefList(tv); onRootsLoaded(); }, 2.5f);
            var p3 = BindChannelClient.OpenPinned(job.EditorRef, "StaffDetailsSections", tv => { staffSecs = FMProtocol.ExtractInteropRefList(tv); onRootsLoaded(); }, 2.5f);
            if (p1 != null) job.Pins.Add(p1);
            if (p2 != null) job.Pins.Add(p2);
            if (p3 != null) job.Pins.Add(p3);
        }

        private enum EditMode { Generic, Contract, StaffDetails, FavouredRow }

        private static void ProcessGenericSections(EditJob job, List<InteropReference> genericSecs, Action onDone)
        {
            Status = $"Editing Details & Favoured Personnel (UID {job.StaffUid})...";

            InteropReference detailsSec = null;
            InteropReference favSec = null;

            if (genericSecs != null)
            {
                for (int i = 0; i < genericSecs.Count; i++)
                {
                    string pid = FMProtocol.SafePid(genericSecs[i]);
                    if (pid.StartsWith("0:0,")) detailsSec = genericSecs[i];
                    else if (pid.StartsWith("0:4,")) favSec = genericSecs[i];
                }
            }

            if (detailsSec == null) detailsSec = FMProtocol.BuildEditorFieldRef(Plugin.SessionGuid, job.StaffUid, job.Esid, 0);
            if (favSec == null) favSec = FMProtocol.BuildEditorFieldRef(Plugin.SessionGuid, job.StaffUid, job.Esid, 4);

            // 1. Set "Retire after current contract" = False (0:0, 1:42)
            var retireRef = FMProtocol.BuildEditorFieldRef(Plugin.SessionGuid, job.StaffUid, job.Esid, 0, 42);
            BindChannelClient.WritePropDiag(retireRef, "PropertyValue", FMProtocol.DynBool(false), diag =>
            {
                AuditLog.AppendLine($"  [Detail] Retire(0:0,1:42) <= False | {diag}");
                // 2. Add Human Manager to Favoured Personnel (0:4)
                ProcessFavouredPersonnel(job, favSec, onDone);
            });
        }

        private static void ProcessFavouredPersonnel(EditJob job, InteropReference favRef, Action onDone)
        {
            // Pin favRef :: Fields/Sections open so C++ activates the 0:4 table!
            var favPin = BindChannelClient.OpenPinned(favRef, "Fields", null, 1.0f);
            if (favPin != null) job.Pins.Add(favPin);

            ReadChildRefs(favRef, existingRows =>
            {
                AuditLog.AppendLine($"  [Favoured] Existing rows under 0:4: {existingRows.Count}");
                for (int i = 0; i < existingRows.Count; i++)
                    AuditLog.AppendLine($"    existing[{i}]: {FMProtocol.SafePid(existingRows[i])}");

                // Send SetDatabaseRecordSearch(HumanPersonRef) -> delay -> ConfirmDatabaseRecordSearch(NullReference.Instance)!
                var humanPersonRef = FMProtocol.BuildPersonRef(Plugin.SessionGuid, Plugin.HumanUid);
                try
                {
                    Plugin.LiveInterop.SendEvent(
                        (uint)InteropEventIDs.EventFmxSetDatabaseRecordSearch,
                        favRef,
                        FMProtocol.DynInteropRef(humanPersonRef));
                    AuditLog.AppendLine($"  [Favoured] Sent SetDatabaseRecordSearch(HumanUid={Plugin.HumanUid}) -> {FMProtocol.SafePid(favRef)}");
                }
                catch (Exception ex)
                {
                    AuditLog.AppendLine($"  [Favoured] SetSearch err: {ex.Message}");
                }

                BindChannelClient.Delay(0.35f, () =>
                {
                    try
                    {
                        TypedValue nullRefVal = TypedValue.Null;
                        try
                        {
                            var nr = NullReference.Instance ?? new NullReference();
                            nullRefVal = TypedValue.Create(nr);
                        }
                        catch { }

                        Plugin.LiveInterop.SendEvent(
                            (uint)InteropEventIDs.EventFmxConfirmDatabaseRecordSearch,
                            favRef,
                            nullRefVal);
                        AuditLog.AppendLine($"  [Favoured] Sent ConfirmDatabaseRecordSearch(NullReference)!");
                    }
                    catch (Exception ex)
                    {
                        AuditLog.AppendLine($"  [Favoured] ConfirmSearch err: {ex.Message}");
                    }

                    BindChannelClient.Delay(0.55f, () =>
                    {
                        // Re-read child rows of 0:4 to find the newly added row and set Permanent=True + Rating=100!
                        ReadChildRefs(favRef, afterRows =>
                        {
                            AuditLog.AppendLine($"  [Favoured] After-confirm rows under 0:4: {afterRows.Count}");
                            if (afterRows.Count == 0)
                            {
                                onDone?.Invoke();
                                return;
                            }

                            // Inspect newly added rows (those not in existingRows, or the last row if count unchanged)
                            var existingPids = new Dictionary<string, bool>();
                            for (int i = 0; i < existingRows.Count; i++) existingPids[FMProtocol.SafePid(existingRows[i])] = true;

                            var rowsToEdit = new List<InteropReference>();
                            for (int i = 0; i < afterRows.Count; i++)
                            {
                                string pid = FMProtocol.SafePid(afterRows[i]);
                                AuditLog.AppendLine($"    after[{i}]: {pid}");
                                if (!existingPids.ContainsKey(pid))
                                    rowsToEdit.Add(afterRows[i]);
                            }
                            if (rowsToEdit.Count == 0)
                            {
                                // Fallback: inspect the last row (in case user was already added previously)
                                rowsToEdit.Add(afterRows[afterRows.Count - 1]);
                            }

                            WalkList(job, rowsToEdit, 0, 1, EditMode.FavouredRow, onDone);
                        });
                    });
                });
            });
        }

        private static void ProcessContractSections(EditJob job, List<InteropReference> contractSecs, Action onDone)
        {
            Status = $"Editing Contract (£0/wk + 10yr) for UID {job.StaffUid}...";
            var targets = (contractSecs != null && contractSecs.Count > 0)
                ? contractSecs
                : new List<InteropReference> { FMProtocol.BuildEditorFieldRef(Plugin.SessionGuid, job.StaffUid, job.Esid, 14) };

            WalkList(job, targets, 0, 0, EditMode.Contract, onDone);
        }

        private static void ReadChildRefs(InteropReference parentRef, Action<List<InteropReference>> onDone)
        {
            // Query all container properties in parallel (Sections, SegmentedSections, Fields, plus any auto-detected)
            var props = new List<string>(ContainerPropNames);
            int left = props.Count;
            var combined = new List<InteropReference>();
            var seen = new Dictionary<string, bool>();

            for (int i = 0; i < props.Count; i++)
            {
                string propName = props[i];
                BindChannelClient.ReadProp(parentRef, propName, tv =>
                {
                    var list = FMProtocol.ExtractInteropRefList(tv);
                    for (int j = 0; j < list.Count; j++)
                    {
                        string pid = FMProtocol.SafePid(list[j]);
                        if (!seen.ContainsKey(pid))
                        {
                            seen[pid] = true;
                            combined.Add(list[j]);
                        }
                    }
                    left--;
                    if (left <= 0) onDone?.Invoke(combined);
                }, 1.5f);
            }
        }

        private static void WalkList(EditJob job, List<InteropReference> nodes, int idx, int depth, EditMode mode, Action onDone)
        {
            if (nodes == null || idx >= nodes.Count || depth > 6)
            {
                onDone?.Invoke();
                return;
            }

            // Process up to 3 siblings concurrently for speed + stability
            int batch = Math.Min(3, nodes.Count - idx);
            int remaining = batch;
            for (int i = 0; i < batch; i++)
            {
                var node = nodes[idx + i];
                WalkNode(job, node, depth, mode, () =>
                {
                    remaining--;
                    if (remaining <= 0)
                    {
                        WalkList(job, nodes, idx + batch, depth, mode, onDone);
                    }
                });
            }
        }

        private static void WalkNode(EditJob job, InteropReference fieldRef, int depth, EditMode mode, Action onDone)
        {
            if (depth > 6)
            {
                onDone?.Invoke();
                return;
            }

            ReadChildRefs(fieldRef, children =>
            {
                if (children.Count > 0)
                {
                    WalkList(job, children, 0, depth + 1, mode, onDone);
                    return;
                }

                // Leaf node! Inspect and edit according to mode
                InspectAndEditLeaf(job, fieldRef, mode, onDone);
            });
        }

        private static void InspectAndEditLeaf(EditJob job, InteropReference leafRef, EditMode mode, Action onDone)
        {
            string name = "";
            int maxVal = -1;
            int minVal = -1;
            bool isReadOnly = false;
            TypedValue curVal = null;
            TypedValue maxTv = null;
            bool isOptional = false;
            bool isOptTicked = true;
            int left = 6;

            Action decide = () =>
            {
                left--;
                if (left > 0) return;

                string pid = FMProtocol.SafePid(leafRef);
                string cleanName = FMProtocol.CleanText(name);
                string low = cleanName.ToLowerInvariant();
                string curDesc = FMProtocol.DescribeTypedValue(curVal);

                if (isReadOnly)
                {
                    AuditLog.AppendLine($"  [RO] {cleanName} ({pid}) cur={curDesc}");
                    job.FieldsSkipped++;
                    onDone?.Invoke();
                    return;
                }

                if (mode == EditMode.FavouredRow)
                {
                    bool isPerm = low.Contains("永久") || low.Contains("permanent") || pid.Contains(",2:3,");
                    bool isRating = maxVal == 100 || low.Contains("程度") || low.Contains("水平") || low.Contains("level") || low.Contains("rating");

                    if (isPerm)
                    {
                        BindChannelClient.WritePropDiag(leafRef, "PropertyValue", FMProtocol.DynBool(true), diag =>
                        {
                            job.FieldsEdited++;
                            AuditLog.AppendLine($"  [FAV-SET] {cleanName} ({pid}) <= True | {diag}");
                            onDone?.Invoke();
                        });
                        return;
                    }
                    if (isRating)
                    {
                        BindChannelClient.WritePropDiag(leafRef, "PropertyValue", FMProtocol.DynInt(100), diag =>
                        {
                            job.FieldsEdited++;
                            AuditLog.AppendLine($"  [FAV-SET] {cleanName} ({pid}) <= 100 | {diag}");
                            onDone?.Invoke();
                        });
                        return;
                    }

                    AuditLog.AppendLine($"  [FAV-INFO] {cleanName} ({pid}) [min={minVal},max={maxVal}] cur={curDesc}");
                    onDone?.Invoke();
                    return;
                }

                if (mode == EditMode.Contract)
                {
                    // Explicitly disable "Will leave at end of contract" / "Consider options" / "Waive compensation" booleans
                    bool isLeaveOrWaiveBool =
                        pid.StartsWith("0:14,1:0,2:0,3:11,") ||
                        pid.StartsWith("0:14,1:0,2:0,3:12,") ||
                        pid.StartsWith("0:14,1:0,2:1,3:2,") ||
                        low.Contains("到期后离开") || low.Contains("放弃赔偿金") || low.Contains("解约条款");

                    if (isLeaveOrWaiveBool && curVal != null && !curVal.IsNull && curVal.DataType != null && curVal.DataType.Name == "Boolean")
                    {
                        if (curVal.TryGet<bool>(out bool bCur) && !bCur)
                        {
                            job.FieldsAlreadyMax++;
                            AuditLog.AppendLine($"  [CONTRACT-OK] {cleanName} ({pid}) already False");
                            onDone?.Invoke();
                            return;
                        }
                        BindChannelClient.WritePropDiag(leafRef, "PropertyValue", FMProtocol.DynBool(false), diag =>
                        {
                            job.FieldsEdited++;
                            AuditLog.AppendLine($"  [CONTRACT-BOOL] {cleanName} ({pid}) <= False | {diag}");
                            onDone?.Invoke();
                        });
                        return;
                    }

                    // Detect Weekly Wage (exact wage + rise/drop % fields)
                    bool isWage = low == "工资" || low.Contains("周薪") || low.Contains("薪水") || low.Contains("wage") ||
                                  low.Contains("工资每年上浮") || low.Contains("升级工资上浮") || low.Contains("升入顶级联赛工资") ||
                                  pid.StartsWith("0:14,1:0,2:0,3:4,");
                    // Detect Contract Expiry Date (MUST be a GameDate field, never a Boolean!)
                    bool isGameDateField = FMProtocol.TryExtractGameDate(curVal, out _) || FMProtocol.TryExtractGameDate(maxTv, out _);
                    bool isExpiry = isGameDateField && (cleanName == "合同到期" || low.Contains("到期日") || low.Contains("结束日期") || low.Contains("expiry") || low.Contains("end date") || pid.StartsWith("0:14,1:0,2:0,3:3,"));

                    if (isWage)
                    {
                        TypedValue wagePayload;
                        // Match exact value shape: DynamicReference (DisplayValue+PropertyValue) vs plain DynamicNumber
                        if (curVal != null && !curVal.IsNull && curVal.Get()?.TryCast<SI.Core.Record>() != null)
                            wagePayload = FMProtocol.DynRef(FMProtocol.BuildDisplayPropValue("£0/周", 0));
                        else
                            wagePayload = FMProtocol.DynInt(0);

                        BindChannelClient.WritePropDiag(leafRef, "PropertyValue", wagePayload, diag =>
                        {
                            job.FieldsEdited++;
                            AuditLog.AppendLine($"  [CONTRACT-WAGE] {cleanName} ({pid}) <= £0 | {diag}");
                            onDone?.Invoke();
                        });
                        return;
                    }

                    if (isExpiry)
                    {
                        int curYear = 2026;
                        try { if (TrainingManager.HasGameDate) curYear = GameDate.ToDateTime(TrainingManager.LatestGameDate).Year; } catch { }

                        var targetDate = new GameDate(new Il2CppSystem.DateTime(curYear + 10, 6, 30));
                        if (FMProtocol.TryExtractGameDate(maxTv, out var maxGd) && targetDate.m_packedDate > maxGd.m_packedDate)
                        {
                            targetDate = maxGd;
                        }
                        string targetStr = "";
                        try { targetStr = GameDate.ToDateTime(targetDate).ToString("yyyy-MM-dd"); } catch { }

                        Action writeExp = () =>
                        {
                            BindChannelClient.WritePropDiag(leafRef, "PropertyValue", FMProtocol.DynGameDate(targetDate), diag =>
                            {
                                job.FieldsEdited++;
                                AuditLog.AppendLine($"  [CONTRACT-EXP] {cleanName} ({pid}) <= {targetStr} (max={FMProtocol.DescribeTypedValue(maxTv)}) | {diag}");
                                onDone?.Invoke();
                            });
                        };

                        if (isOptional && !isOptTicked)
                        {
                            BindChannelClient.WritePropDiag(leafRef, "IsOptionalFieldTicked", FMProtocol.DynBool(true), _ => writeExp());
                        }
                        else
                        {
                            writeExp();
                        }
                        return;
                    }

                    AuditLog.AppendLine($"  [CONTRACT-SKIP] {cleanName} ({pid}) [min={minVal},max={maxVal},opt={isOptional}/{isOptTicked}] cur={curDesc}");
                    job.FieldsSkipped++;
                    onDone?.Invoke();
                    return;
                }

                // EditMode.StaffDetails
                int targetVal = -999999;

                // 1. CA / PA (ONLY when maxVal == 200! Never match 1-20 attributes like '判断球员潜力'!)
                if (maxVal == 200)
                {
                    targetVal = 200;
                }
                // 2. Reputations (max == 10000) -> Keep LOW (100) so big clubs ignore them & low-tier clubs keep them
                else if (maxVal == 10000 || low.Contains("声望") || low.Contains("reputation"))
                {
                    targetVal = 100;
                }
                // 3. 1..20 attributes (coaching, mental, GK, medical, scouting, management, hidden personality, job suitabilities)
                else if (maxVal == 20 && minVal >= 0 && minVal <= 1)
                {
                    // Keep non-player tactical tendencies (0:10,1:2,2:1,3:1,*) untouched so staff keep natural styles
                    if (pid.StartsWith("0:10,1:2,2:1,3:1,"))
                    {
                        targetVal = -999999;
                    }
                    else if (low.Contains("雄心") || low.Contains("野心") || low.Contains("ambition") ||
                             low.Contains("争论") || low.Contains("争议") || low.Contains("controversy") ||
                             low.Contains("肮脏") || low.Contains("dirtiness") ||
                             low.Contains("易受伤") || low.Contains("injury"))
                    {
                        targetVal = 1;
                    }
                    else
                    {
                        bool skipPref = low.Contains("风格") || low.Contains("阵型") || low.Contains("倾向") ||
                                        low.Contains("偏好") || low.Contains("tendency") || low.Contains("prefer") || low.Contains("style");
                        if (!skipPref)
                        {
                            targetVal = 20;
                        }
                    }
                }

                if (targetVal != -999999)
                {
                    if (FMProtocol.TryExtractInt(curVal, out int curInt) && curInt == targetVal)
                    {
                        job.FieldsAlreadyMax++;
                        AuditLog.AppendLine($"  [OK] {cleanName} ({pid}) already {targetVal}");
                        onDone?.Invoke();
                        return;
                    }

                    Status = $"Editing {cleanName} <= {targetVal}...";
                    BindChannelClient.WritePropDiag(leafRef, "PropertyValue", FMProtocol.DynInt(targetVal), diag =>
                    {
                        job.FieldsEdited++;
                        AuditLog.AppendLine($"  [SET] {cleanName} ({pid}) [min={minVal},max={maxVal}] <= {targetVal} | {diag}");
                        onDone?.Invoke();
                    });
                }
                else
                {
                    job.FieldsSkipped++;
                    AuditLog.AppendLine($"  [SKIP] {cleanName} ({pid}) [min={minVal},max={maxVal}] cur={curDesc}");
                    onDone?.Invoke();
                }
            };

            BindChannelClient.ReadProp(leafRef, "Name", tv => { try { name = tv?.AsString() ?? ""; } catch { } decide(); }, 1.2f);
            BindChannelClient.ReadProp(leafRef, "MaxValue", tv => { maxTv = tv; FMProtocol.TryExtractInt(tv, out maxVal); decide(); }, 1.2f);
            BindChannelClient.ReadProp(leafRef, "MinValue", tv => { FMProtocol.TryExtractInt(tv, out minVal); decide(); }, 1.2f);
            BindChannelClient.ReadProp(leafRef, "IsReadOnly", tv => { try { if (tv != null && !tv.IsNull) tv.TryGet<bool>(out isReadOnly); } catch { } decide(); }, 1.2f);
            BindChannelClient.ReadProp(leafRef, "PropertyValue", tv => { curVal = tv; decide(); }, 1.2f);
            BindChannelClient.ReadProp(leafRef, "IsOptional", tv =>
            {
                try { if (tv != null && !tv.IsNull) tv.TryGet<bool>(out isOptional); } catch { }
                if (isOptional)
                {
                    BindChannelClient.ReadProp(leafRef, "IsOptionalFieldTicked", tv2 =>
                    {
                        try { if (tv2 != null && !tv2.IsNull) tv2.TryGet<bool>(out isOptTicked); } catch { }
                        decide();
                    }, 1.0f);
                }
                else
                {
                    decide();
                }
            }, 1.2f);
        }

        private static void FinishJob(EditJob job, string msg)
        {
            // Release all pinned channels (closes person::Editor & section channels cleanly)
            for (int i = job.Pins.Count - 1; i >= 0; i--)
            {
                try { job.Pins[i]?.Dispose(); } catch { }
            }
            job.Pins.Clear();

            try { File.WriteAllText(MapDumpPath, AuditLog.ToString(), Encoding.UTF8); } catch { }

            Status = msg;
            Plugin.Logger?.LogInfo($"[StaffEditor] {msg}");
            _busy = false;
            try { job.OnFinished?.Invoke(msg); } catch { }
            TryStartNext();
        }
    }
}
