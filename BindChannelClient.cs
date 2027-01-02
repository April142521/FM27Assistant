using System;
using System.Collections.Generic;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace FM27TrainingScheduler
{
    /// <summary>
    /// Minimal read-only, pin, persistent-subscription, and delay client over SI.Bindable.Bindings.
    /// Zero Harmony hooks required; idle Tick() returns immediately in O(1).
    /// </summary>
    internal static class BindChannelClient
    {
        internal sealed class PinHandle : IDisposable
        {
            public Bindings.Key RootKey;
            public Bindings.Key PropKey;
            public Bindings.ValueChangedCallback Callback;
            public Il2CppSystem.Object Owner;
            public bool Disposed;
            public TypedValue LatestValue;
            public bool ReceivedPostBind;

            public TypedValue ReadCurrent()
            {
                if (Disposed || Plugin.LiveBindings == null) return LatestValue;
                try
                {
                    var pk = PropKey;
                    if (Plugin.LiveBindings.TryGetNode(ref pk, out var node) && node != null)
                    {
                        LatestValue = node.Value;
                        return node.Value;
                    }
                }
                catch { }
                return LatestValue;
            }

            public void Dispose()
            {
                if (Disposed) return;
                Disposed = true;
                CleanupKeys(RootKey, PropKey, Callback);
            }
        }

        private sealed class PendingRead
        {
            public Bindings.Key RootKey;
            public Bindings.Key PropKey;
            public Bindings.ValueChangedCallback Callback;
            public Il2CppSystem.Object Owner;
            public Action<TypedValue> OnReadDone;
            public float TimeoutAt;
            public int FramesElapsed;
            public bool ReceivedPostBind;
            public bool GotNonNull;
            public TypedValue LastValue;
        }

        private sealed class DelayedAction
        {
            public float FireAt;
            public Action Callback;
        }

        private static readonly List<PendingRead> ActiveReads = new List<PendingRead>();
        private static readonly List<DelayedAction> DelayedActions = new List<DelayedAction>();
        private static int _seq = 1;

        public static bool IsIdle => ActiveReads.Count == 0 && DelayedActions.Count == 0;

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
        /// Opens a persistent binding subscription on a target property.
        /// Invokes onChanged for every post-bind update as well as any non-null value pushed synchronously inside Bind().
        /// </summary>
        public static PinHandle OpenPersistent(InteropReference target, string propName, Action<TypedValue> onChanged)
        {
            if (Plugin.LiveBindings == null || target == null || string.IsNullOrEmpty(propName))
                return null;

            try
            {
                var bindings = Plugin.LiveBindings;
                int id = _seq++;

                var rootBp = new BindingPath($"fm27ts_s{id}");
                Il2CppSystem.ReadOnlySpan<char> rootSpan = rootBp;
                var rootKey = bindings.Create(ref rootSpan, Bindings.NodeFlags.None);
                bindings.Set(ref rootKey, FMProtocol.DynInteropRef(target), Bindings.SetFlags.Default);

                var propBp = new BindingPath(propName);
                Il2CppSystem.ReadOnlySpan<char> propSpan = propBp;
                var propKey = bindings.Create(ref rootKey, ref propSpan, Bindings.NodeFlags.None);

                var handle = new PinHandle
                {
                    RootKey = rootKey,
                    PropKey = propKey,
                    Owner = new Il2CppSystem.Object()
                };

                bool inBind = true;
                Bindings.ValueChangedCallback cb = (Action<Bindings.Key, TypedValue>)((k, tv) =>
                {
                    if (handle.Disposed) return;
                    if (inBind && (tv == null || tv.IsNull)) return;
                    handle.ReceivedPostBind = !inBind || (tv != null && !tv.IsNull);
                    handle.LatestValue = tv;
                    try { onChanged?.Invoke(tv); }
                    catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPersistent({propName}) cb err: {ex.Message}"); }
                });
                handle.Callback = cb;

                bindings.Bind(ref propKey, handle.Owner, cb);
                inBind = false;

                var existing = handle.ReadCurrent();
                if (existing != null && !existing.IsNull && handle.LatestValue == null)
                {
                    handle.LatestValue = existing;
                    try { onChanged?.Invoke(existing); }
                    catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPersistent({propName}) init err: {ex.Message}"); }
                }

                return handle;
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[BindClient] OpenPersistent({propName}) err: {ex.Message}");
                return null;
            }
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

                var rootBp = new BindingPath($"fm27ts_p{id}");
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

                var handle = new PinHandle
                {
                    RootKey = rootKey,
                    PropKey = propKey,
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
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPinned({propName}) cb err: {ex.Message}"); }
                    }
                });
                handle.Callback = cb;

                bindings.Bind(ref propKey, handle.Owner, cb);
                inBind = false;

                if (onValue != null)
                {
                    Delay(timeoutSec, () =>
                    {
                        if (fired || handle.Disposed) return;
                        fired = true;
                        TypedValue val = handle.LatestValue;
                        if (val == null || val.IsNull)
                            val = handle.ReadCurrent();
                        try { onValue(val); }
                        catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OpenPinned({propName}) timeout cb err: {ex.Message}"); }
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
                var bindings = Plugin.LiveBindings;
                int id = _seq++;

                var rootBp = new BindingPath($"fm27ts_r{id}");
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

                var op = new PendingRead
                {
                    RootKey = rootKey,
                    PropKey = propKey,
                    Owner = new Il2CppSystem.Object(),
                    OnReadDone = onDone,
                    TimeoutAt = UnityEngine.Time.realtimeSinceStartup + timeoutSec
                };

                bool inBind = true;
                Bindings.ValueChangedCallback cb = (Action<Bindings.Key, TypedValue>)((k, tv) =>
                {
                    if (inBind) return;
                    op.ReceivedPostBind = true;
                    op.LastValue = tv;
                    if (tv != null && !tv.IsNull)
                        op.GotNonNull = true;
                });
                op.Callback = cb;

                bindings.Bind(ref propKey, op.Owner, cb);
                inBind = false;
                ActiveReads.Add(op);
            }
            catch (Exception ex)
            {
                Plugin.Logger?.LogWarning($"[BindClient] ReadProp({propName}) err: {ex.Message}");
                onDone?.Invoke(null);
            }
        }

        public static void Tick(float now)
        {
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

            if (ActiveReads.Count == 0 || Plugin.LiveBindings == null) return;

            for (int i = ActiveReads.Count - 1; i >= 0; i--)
            {
                var op = ActiveReads[i];
                op.FramesElapsed++;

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

                bool gotNullSettled = op.ReceivedPostBind && op.FramesElapsed >= 15;
                bool timedOut = now >= op.TimeoutAt;

                if (op.GotNonNull || gotNullSettled || timedOut)
                {
                    ActiveReads.RemoveAt(i);
                    CleanupKeys(op.RootKey, op.PropKey, op.Callback);
                    try { op.OnReadDone?.Invoke(nodeVal); }
                    catch (Exception ex) { Plugin.Logger?.LogWarning($"[BindClient] OnReadDone err: {ex.Message}"); }
                }
            }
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
