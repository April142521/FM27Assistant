using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace FM27Assistant
{
    /// <summary>
    /// Reliable main-thread async RPC client over FM27's SI.Bindable.Bindings + GameInteropSubsystem.
    /// Fixes v0.4.0 issues:
    /// 1. Ignores the synchronous initial &lt;Null&gt; callback fired inside Bindings.Bind().
    /// 2. Supports PinHandle (OpenPinned) so person::Editor and section lists stay open for the full edit session.
    /// 3. Waits for real OpenChannel + initial value before writing, verifies UpdateChannelData fired
    ///    (falling back to direct GameInteropSubsystem.UpdateChannelData if Bindings.Set didn't dispatch it),
    ///    and keeps the channel open briefly to let game_plugin.dll commit &amp; echo the new value.
    /// 4. Provides Delay() timers on the Unity main thread.
    /// </summary>
    internal static class BindChannelClient
    {
        internal sealed class PinHandle : IDisposable
        {
            public Bindings.Key RootKey;
            public Bindings.Key PropKey;
            public ulong PropKeyU64;
            public Bindings.ValueChangedCallback Callback;
            public Il2CppSystem.Object Owner;
            public bool Disposed;
            public TypedValue LatestValue;
            public bool ReceivedPostBind;

            public void Dispose()
            {
                if (Disposed) return;
                Disposed = true;
                CleanupKeys(RootKey, PropKey, Callback);
            }
        }

        private sealed class PendingOp
        {
            public bool IsWrite;
            public string TargetPid;
            public string PropName;
            public Bindings.Key RootKey;
            public Bindings.Key PropKey;
            public ulong PropKeyU64;
            public Bindings.ValueChangedCallback Callback;
            public Il2CppSystem.Object Owner;
            public TypedValue WriteValue;
            public Action<TypedValue> OnReadDone;
            public Action<string> OnWriteDone;
            public float TimeoutAt;
            public int FramesElapsed;
            public bool ReceivedPostBind;
            public bool GotNonNull;
            public TypedValue LastValue;
            public string BeforeDesc;
            public bool WriteSent;
            public bool DirectFallbackSent;
            public string WriteVia;
            public int PostWriteFrames;
        }

        private sealed class DelayedAction
        {
            public float FireAt;
            public Action Callback;
        }

        private static readonly List<PendingOp> ActiveOps = new List<PendingOp>();
        private static readonly List<DelayedAction> DelayedActions = new List<DelayedAction>();
        private static readonly ConcurrentDictionary<ulong, bool> SeenUpdates = new ConcurrentDictionary<ulong, bool>();
        private static int _seq = 1;

        public static int ActiveCount => ActiveOps.Count;

        public static void NotifyUpdateChannelSeen(ulong keyU64)
        {
            SeenUpdates[keyU64] = true;
        }

        public static void Delay(float seconds, Action onDone)
        {
            if (onDone == null) return;
            DelayedActions.Add(new DelayedAction
            {
                FireAt = UnityEngine.Time.realtimeSinceStartup + Math.Max(0.01f, seconds),
                Callback = onDone
            });
        }

        /// <summary>
        /// Opens and pins a binding channel open until Dispose() is called.
        /// Invokes onValue once a non-null reply arrives (or timeout expires).
        /// </summary>
        public static PinHandle OpenPinned(InteropReference target, string propName, Action<TypedValue> onValue = null, float timeoutSec = 3.0f)
        {
            return OpenPinnedWithContext(target, propName, null, onValue, timeoutSec);
        }

        public static PinHandle OpenPinnedWithContext(
            InteropReference target,
            string propName,
            Dictionary<string, TypedValue> contexts,
            Action<TypedValue> onValue = null,
            float timeoutSec = 3.0f)
        {
            if (Plugin.LiveBindings == null || target == null || string.IsNullOrEmpty(propName))
            {
                onValue?.Invoke(null);
                return null;
            }

            try
            {
                var bindings = Plugin.LiveBindings;
                int id = _seq++;

                var rootBp = new BindingPath($"fm27ast_p{id}");
                Il2CppSystem.ReadOnlySpan<char> rootSpan = rootBp;
                var rootKey = bindings.Create(ref rootSpan, Bindings.NodeFlags.None);
                bindings.Set(ref rootKey, FMProtocol.DynInteropRef(target), Bindings.SetFlags.Default);

                if (contexts != null)
                {
                    foreach (var kv in contexts)
                    {
                        if (string.IsNullOrEmpty(kv.Key)) continue;
                        var ctxBp = new BindingPath(kv.Key);
                        Il2CppSystem.ReadOnlySpan<char> ctxSpan = ctxBp;
                        var ctxKey = bindings.Create(ref rootKey, ref ctxSpan, Bindings.NodeFlags.None);
                        bindings.Set(ref ctxKey, kv.Value, Bindings.SetFlags.Default);
                    }
                }

                var propBp = new BindingPath(propName);
                Il2CppSystem.ReadOnlySpan<char> propSpan = propBp;
                var propKey = bindings.Create(ref rootKey, ref propSpan, Bindings.NodeFlags.None);
                ulong pkU64 = Bindings.Key.op_Implicit(ref propKey);

                var handle = new PinHandle
                {
                    RootKey = rootKey,
                    PropKey = propKey,
                    PropKeyU64 = pkU64,
                    Owner = new Il2CppSystem.Object()
                };

                bool inBind = true;
                bool fired = false;
                Bindings.ValueChangedCallback cb = (Action<Bindings.Key, TypedValue>)((k, tv) =>
                {
                    if (inBind || handle.Disposed) return;
                    handle.ReceivedPostBind = true;
                    handle.LatestValue = tv;
                    if (!fired && tv != null && !tv.IsNull)
                    {
                        fired = true;
                        try { onValue?.Invoke(tv); }
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPinned cb err: {ex.Message}"); }
                    }
                });
                handle.Callback = cb;

                bindings.Bind(ref propKey, handle.Owner, cb);
                inBind = false;

                // Safety fallback timer in case the property genuinely returns null or times out
                if (onValue != null)
                {
                    Delay(timeoutSec, () =>
                    {
                        if (fired || handle.Disposed) return;
                        fired = true;
                        TypedValue val = handle.LatestValue;
                        if (val == null || val.IsNull)
                        {
                            try
                            {
                                var pk = handle.PropKey;
                                if (Plugin.LiveBindings != null && Plugin.LiveBindings.TryGetNode(ref pk, out var node) && node != null)
                                    val = node.Value;
                            }
                            catch { }
                        }
                        try { onValue(val); }
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPinned timeout cb err: {ex.Message}"); }
                    });
                }

                return handle;
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[BindClient] OpenPinned({propName}) err: {ex.Message}");
                onValue?.Invoke(null);
                return null;
            }
        }

        public static void ReadProp(InteropReference target, string propName, Action<TypedValue> onDone, float timeoutSec = 2.0f)
        {
            ReadPropWithContext(target, propName, null, onDone, timeoutSec);
        }

        public static void ReadPropWithContext(
            InteropReference target,
            string propName,
            Dictionary<string, TypedValue> contexts,
            Action<TypedValue> onDone,
            float timeoutSec = 2.0f)
        {
            if (Plugin.LiveBindings == null || target == null || string.IsNullOrEmpty(propName))
            {
                onDone?.Invoke(null);
                return;
            }

            try
            {
                var op = CreateBoundOp(target, propName, contexts, false, null, onDone, null, timeoutSec);
                if (op != null) ActiveOps.Add(op);
                else onDone?.Invoke(null);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[BindClient] ReadProp({propName}) err: {ex.Message}");
                onDone?.Invoke(null);
            }
        }

        public static void WriteProp(InteropReference target, string propName, TypedValue newValue, Action onDone = null, float timeoutSec = 3.0f)
        {
            WritePropWithContextDiag(target, propName, null, newValue, _ => onDone?.Invoke(), timeoutSec);
        }

        public static void WritePropDiag(InteropReference target, string propName, TypedValue newValue, Action<string> onDone = null, float timeoutSec = 3.0f)
        {
            WritePropWithContextDiag(target, propName, null, newValue, onDone, timeoutSec);
        }

        public static void WritePropWithContextDiag(
            InteropReference target,
            string propName,
            Dictionary<string, TypedValue> contexts,
            TypedValue newValue,
            Action<string> onDone = null,
            float timeoutSec = 3.0f)
        {
            if (Plugin.LiveBindings == null || target == null || string.IsNullOrEmpty(propName))
            {
                onDone?.Invoke("skip(null-arg)");
                return;
            }

            try
            {
                var op = CreateBoundOp(target, propName, contexts, true, newValue, null, onDone, timeoutSec);
                if (op != null) ActiveOps.Add(op);
                else onDone?.Invoke("skip(create-failed)");
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[BindClient] WriteProp({propName}) err: {ex.Message}");
                onDone?.Invoke("err:" + ex.Message);
            }
        }

        private static PendingOp CreateBoundOp(
            InteropReference target,
            string propName,
            Dictionary<string, TypedValue> contexts,
            bool isWrite,
            TypedValue writeValue,
            Action<TypedValue> onReadDone,
            Action<string> onWriteDone,
            float timeoutSec)
        {
            var bindings = Plugin.LiveBindings;
            int id = _seq++;

            var rootBp = new BindingPath($"fm27ast_n{id}");
            Il2CppSystem.ReadOnlySpan<char> rootSpan = rootBp;
            var rootKey = bindings.Create(ref rootSpan, Bindings.NodeFlags.None);
            bindings.Set(ref rootKey, FMProtocol.DynInteropRef(target), Bindings.SetFlags.Default);

            if (contexts != null)
            {
                foreach (var kv in contexts)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    var ctxBp = new BindingPath(kv.Key);
                    Il2CppSystem.ReadOnlySpan<char> ctxSpan = ctxBp;
                    var ctxKey = bindings.Create(ref rootKey, ref ctxSpan, Bindings.NodeFlags.None);
                    bindings.Set(ref ctxKey, kv.Value, Bindings.SetFlags.Default);
                }
            }

            var propBp = new BindingPath(propName);
            Il2CppSystem.ReadOnlySpan<char> propSpan = propBp;
            var propKey = bindings.Create(ref rootKey, ref propSpan, Bindings.NodeFlags.None);
            ulong pkU64 = Bindings.Key.op_Implicit(ref propKey);

            var op = new PendingOp
            {
                IsWrite = isWrite,
                TargetPid = FMProtocol.SafePid(target),
                PropName = propName,
                RootKey = rootKey,
                PropKey = propKey,
                PropKeyU64 = pkU64,
                Owner = new Il2CppSystem.Object(),
                WriteValue = writeValue,
                OnReadDone = onReadDone,
                OnWriteDone = onWriteDone,
                TimeoutAt = UnityEngine.Time.realtimeSinceStartup + timeoutSec
            };

            bool inBind = true;
            Bindings.ValueChangedCallback cb = (Action<Bindings.Key, TypedValue>)((k, tv) =>
            {
                if (inBind) return; // Ignore synchronous initial <Null> firing inside Bind()!
                op.ReceivedPostBind = true;
                op.LastValue = tv;
                if (tv != null && !tv.IsNull)
                    op.GotNonNull = true;
            });
            op.Callback = cb;

            bindings.Bind(ref propKey, op.Owner, cb);
            inBind = false;
            return op;
        }

        public static void Tick(float now)
        {
            // 1. Fire delayed actions
            if (DelayedActions.Count > 0)
            {
                for (int i = DelayedActions.Count - 1; i >= 0; i--)
                {
                    if (now >= DelayedActions[i].FireAt)
                    {
                        var cb = DelayedActions[i].Callback;
                        DelayedActions.RemoveAt(i);
                        try { cb?.Invoke(); }
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] Delay err: {ex.Message}"); }
                    }
                }
            }

            if (ActiveOps.Count == 0 || Plugin.LiveBindings == null) return;

            for (int i = ActiveOps.Count - 1; i >= 0; i--)
            {
                var op = ActiveOps[i];
                op.FramesElapsed++;

                bool channelOpened = Plugin.OpenChannelMap.ContainsKey(op.PropKeyU64);

                // Poll node value directly as well (in case value was pushed before/without triggering managed cb)
                TypedValue nodeVal = op.LastValue;
                if (op.FramesElapsed >= 2 && (nodeVal == null || nodeVal.IsNull))
                {
                    try
                    {
                        var pk = op.PropKey;
                        if (Plugin.LiveBindings.TryGetNode(ref pk, out var node) && node != null && node.Value != null && !node.Value.IsNull)
                        {
                            nodeVal = node.Value;
                            op.LastValue = nodeVal;
                            op.GotNonNull = true;
                            op.ReceivedPostBind = true;
                        }
                    }
                    catch { }
                }

                if (!op.IsWrite)
                {
                    bool gotNullSettled = channelOpened && op.ReceivedPostBind && op.FramesElapsed >= 15;
                    bool timedOut = now >= op.TimeoutAt;

                    if (op.GotNonNull || gotNullSettled || timedOut)
                    {
                        ActiveOps.RemoveAt(i);
                        CleanupKeys(op.RootKey, op.PropKey, op.Callback);
                        try { op.OnReadDone?.Invoke(nodeVal); }
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OnReadDone err: {ex.Message}"); }
                    }
                }
                else
                {
                    if (!op.WriteSent)
                    {
                        // Wait until channel is REALLY open AND initial value arrived
                        // (also allow coalesced UI channels where GotNonNull arrived without a duplicate OpenChannel)
                        bool readyToWrite =
                            (channelOpened && op.GotNonNull && op.FramesElapsed >= 3) ||
                            (!channelOpened && op.GotNonNull && op.FramesElapsed >= 4) ||
                            (channelOpened && op.FramesElapsed >= 18) ||
                            (op.FramesElapsed >= 35);

                        if (readyToWrite)
                        {
                            op.BeforeDesc = FMProtocol.DescribeTypedValue(nodeVal);
                            SeenUpdates.TryRemove(op.PropKeyU64, out _);

                            try
                            {
                                var pk = op.PropKey;
                                var flags = (Bindings.SetFlags)((int)Bindings.SetFlags.UpdateHandler | (int)Bindings.SetFlags.ForceUpdateValue);
                                Plugin.LiveBindings.Set(ref pk, op.WriteValue, flags);
                                op.WriteSent = true;
                                op.WriteVia = channelOpened ? "BindingsSet" : (op.GotNonNull ? "BindingsSet(coalesced)" : "BindingsSet(unopened)");
                                op.PostWriteFrames = 0;
                            }
                            catch (Exception ex)
                            {
                                Plugin.Logger?.LogWarning($"[BindClient] Set write err: {ex.Message}");
                                ActiveOps.RemoveAt(i);
                                CleanupKeys(op.RootKey, op.PropKey, op.Callback);
                                try { op.OnWriteDone?.Invoke("err:" + ex.Message); } catch { }
                            }
                        }
                    }
                    else
                    {
                        op.PostWriteFrames++;

                        // Verify that GameInteropSubsystem.UpdateChannelData was ACTUALLY invoked!
                        // If Bindings.Set did not trigger it by frame 3, dispatch directly to LiveInterop
                        // (using our key if opened, or a coalesced existing OpenChannelMap key for same target+prop).
                        if (op.PostWriteFrames == 3 && !op.DirectFallbackSent)
                        {
                            if (SeenUpdates.ContainsKey(op.PropKeyU64))
                            {
                                op.WriteVia = "BindingsSet->Confirmed";
                            }
                            else if (Plugin.LiveInterop != null && channelOpened)
                            {
                                try
                                {
                                    Plugin.LiveInterop.UpdateChannelData(op.PropKey, op.WriteValue);
                                    op.DirectFallbackSent = true;
                                    op.WriteVia = "DirectUpdateChannel";
                                }
                                catch (Exception ex)
                                {
                                    op.WriteVia = "DirectErr:" + ex.Message;
                                }
                            }
                            else if (Plugin.LiveInterop != null && TryFindCoalescedChannelKey(op.TargetPid, op.PropName, out var coalescedKey, out ulong coalescedU64))
                            {
                                if (SeenUpdates.ContainsKey(coalescedU64))
                                {
                                    op.WriteVia = "BindingsSet(coalesced)->Confirmed";
                                }
                                else
                                {
                                    try
                                    {
                                        Plugin.LiveInterop.UpdateChannelData(coalescedKey, op.WriteValue);
                                        op.DirectFallbackSent = true;
                                        op.WriteVia = "DirectUpdateChannel(coalesced)";
                                    }
                                    catch (Exception ex)
                                    {
                                        op.WriteVia = "DirectCoalescedErr:" + ex.Message;
                                    }
                                }
                            }
                            else
                            {
                                op.WriteVia = channelOpened ? "NoUpdateSeen" : (op.GotNonNull ? "BindingsSet(coalesced)" : "ChannelNeverOpened");
                            }
                        }

                        if (op.PostWriteFrames >= 12 || now >= op.TimeoutAt)
                        {
                            string afterDesc = "<null>";
                            try
                            {
                                var pk = op.PropKey;
                                if (Plugin.LiveBindings.TryGetNode(ref pk, out var node) && node != null)
                                    afterDesc = FMProtocol.DescribeTypedValue(node.Value);
                            }
                            catch { }

                            ActiveOps.RemoveAt(i);
                            CleanupKeys(op.RootKey, op.PropKey, op.Callback);
                            string diag = $"before={op.BeforeDesc} -> after={afterDesc} [{op.WriteVia}]";
                            try { op.OnWriteDone?.Invoke(diag); } catch { }
                        }
                    }
                }
            }
        }

        private static bool TryFindCoalescedChannelKey(string targetPid, string propName, out Bindings.Key key, out ulong keyU64)
        {
            key = default;
            keyU64 = 0;
            if (string.IsNullOrEmpty(targetPid) || string.IsNullOrEmpty(propName)) return false;
            try
            {
                foreach (var kv in Plugin.OpenChannelMap)
                {
                    var ci = kv.Value;
                    if (ci == null) continue;
                    if (string.Equals(ci.PersistentId, targetPid, StringComparison.Ordinal) &&
                        !string.IsNullOrEmpty(ci.PropertyStr) &&
                        (string.Equals(ci.PropertyStr, propName, StringComparison.OrdinalIgnoreCase) ||
                         ci.PropertyStr.StartsWith(propName + ":", StringComparison.OrdinalIgnoreCase)))
                    {
                        key = ci.BindKey;
                        keyU64 = kv.Key;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void CleanupKeys(Bindings.Key rootKey, Bindings.Key propKey, Bindings.ValueChangedCallback cb)
        {
            if (Plugin.LiveBindings == null) return;
            try
            {
                var pk = propKey;
                if (cb != null) Plugin.LiveBindings.Unbind(ref pk, cb);
            }
            catch { }
            try
            {
                var rk = rootKey;
                Plugin.LiveBindings.Remove(ref rk);
            }
            catch { }
        }
    }
}
