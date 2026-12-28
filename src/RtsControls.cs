using System;
using System.Collections.Generic;
using System.Reflection;
using Brix.Game;
using Brix.Game.AI;
using Brix.Input;
using Brix.Input.ContextualOrders;
using Brix.UI.Icons;
using UnityEngine;
using UnityEngine.Networking;

// Keep the actor selection, ownership checks and the command channel of the
// original contextual order. Only the issuing player reads keyboard state.
public static class RtsControls
{
    const int Append = 4;
    const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly FieldInfo orders = typeof(BaseLabor).GetField("InstructionQueue", Instance);
    static readonly FieldInfo icons = typeof(BaseLabor).GetField("IconQueue", Instance);
    [ThreadStatic] static Labor replaying;

    public static ActionType LocalAction(ActionType input)
    {
        if (!RtsMode.LocalEnabled()) return input;
        return Encode(input, Input.GetKey(KeyCode.RightShift), Input.GetKey(KeyCode.F));
    }

    // The existing UNet writer and reader both use an Int32 for ActionType.
    // Ctrl retains its context-specific actions. Shift wins over F.
    internal static ActionType Encode(ActionType input, bool rightShift, bool attack)
    {
        bool append = input == ActionType.Ternary || rightShift;
        if (input == ActionType.Secondary) return input;
        if (append) return (ActionType)Append;
        return attack ? ActionType.Ternary : ActionType.Primary;
    }

    public static bool IsAppend(ActionType action)
    {
        return (int)action == Append;
    }

    // The terrain sword is driven by PickingObserver, separately from
    // PickerOrderGiver. F has no native change signal. Dirty only the sword,
    // even if the pointer has not moved since the key was pressed/released.
    public static void UpdateMoveCursor(CursorController controller, List<CursorState> states, ref bool attack)
    {
        if (states == null || states.Count == 0 || !Picking.Instance) return;
        var keys = Picking.Instance.PickingObserver;
        if (keys == null) return;
        bool alternate = keys.IsAltAction;
        bool f = Input.GetKey(KeyCode.F);
        bool next = alternate;
        if ((alternate || f) && RtsMode.LocalEnabled()) {
            var input = keys.IsSecondaryAction ? ActionType.Secondary :
                        alternate ? ActionType.Ternary : ActionType.Primary;
            next = Encode(input, Input.GetKey(KeyCode.RightShift), f) == ActionType.Ternary;
        }
        if (attack == next) return;
        attack = next;
        foreach (var state in states) {
            if (state.icon != CursorIcon.Sword) continue;
            state.Dirty = true;
            controller.UpdateOnNextFrame = true;
        }
    }

    public static bool ValidTarget(GameObject target)
    {
        return target && target.activeInHierarchy;
    }

    // UNet may resolve a despawned unit to null. The native handler uses
    // every subject for formation and GetComponent before checking ownership.
    public static bool LiveSelection(ref GameObject[] actors)
    {
        if (actors == null) return false;
        int live = 0;
        foreach (var actor in actors) if (ValidTarget(actor)) ++live;
        if (live == 0) return false;
        if (live != actors.Length) {
            var filtered = new GameObject[live];
            int i = 0;
            foreach (var actor in actors) if (ValidTarget(actor)) filtered[i++] = actor;
            actors = filtered;
        }
        return true;
    }

    public static bool DropAtPoint(bool shifted, Labor worker)
    {
        // A remote move must never be turned into Drop by the host's Shift.
        return shifted && !RtsMode.Enabled(worker);
    }

    static bool Replaying(Labor worker)
    {
        return ReferenceEquals(replaying, worker);
    }

    public static bool KeepQueue(Labor worker, Labor.DecisionSource source, Queue<IOrderPackage> queue)
    {
        return Replaying(worker) || (source != Labor.DecisionSource.User &&
            queue.Count != 0 && queue.Peek() is PendingClick);
    }

    // BaseLabor.ClearOrderQueue also nulls CurrentTask. Do not lose that
    // task, as it still owns any reservation and completion callbacks.
    public static void Cancel(Labor worker)
    {
        if (!worker || Replaying(worker)) return;
        var q = (Queue<IOrderPackage>)orders.GetValue(worker);
        if (q == null || q.Count == 0) return;
        q.Clear();
        ((Queue<IconKey>)icons.GetValue(worker)).Clear();
    }

    public static ContextualAction Receive(GameObject subject, ContextualActionGroupData group,
        object target, ActionType type, bool queued, Component sender, GameObject[] actors)
    {
        if (!subject) return null;
        var worker = subject.GetComponent<Labor>();
        if (!worker) return null;
        bool manual = RtsMode.Enabled(worker);
        if (IsAppend(type)) {
            if (!manual || !sender || !Affiliation.IsOwnedBy(subject, sender.gameObject)) return null;
            // Delay *resolution*, not just movement. The previous order can
            // change what the unit carries or which kit it is wearing.
            if (worker.PendingTask == null && (worker.IsAvailable() || worker.Activity == Activity.Chilling) &&
                ((Queue<IOrderPackage>)orders.GetValue(worker)).Count == 0)
                type = ActionType.Primary;
            else {
                new PendingClick(sender.gameObject, actors, target).Queue(worker);
                return null;
            }
        }
        if (manual) Cancel(worker);
        return new ContextualAction(subject, group, target, type, queued);
    }

    public static void Resolve(ContextualAction action)
    {
        if (action != null) action.Resolve();
    }

    sealed class PendingClick : IOrderPackage
    {
        readonly GameObject sender;
        readonly GameObject[] actors;
        readonly object target;
        readonly NetworkIdentity identity;
        readonly uint targetId;

        internal PendingClick(GameObject owner, GameObject[] selected, object destination)
        {
            sender = owner;
            actors = selected;
            target = destination;
            var go = target as GameObject;
            if (go) {
                identity = go.GetComponent<NetworkIdentity>();
                if (identity) targetId = identity.netId.Value;
            }
        }

        public Labor.DecisionSource DecisionSource { get { return Labor.DecisionSource.User; } }
        public IconKey IconKey {
            get { return target is Vector3 ? IconKeys._Bricktron_MoveTo : IconKeys._Bricktron_Select; }
        }
        public Motus.Behavior.StaticNode Prepare(BaseLabor worker)
        {
            return OrderPackage<Labor>.Empty.Prepare(worker);
        }
        public void Queue(BaseLabor worker) { worker.QueueOrder(this); }

        public void Send(BaseLabor worker)
        {
            var unit = worker as Labor;
            if (!unit || !sender || !RtsMode.Enabled(unit) ||
                !Affiliation.IsOwnedBy(unit.gameObject, sender)) return;
            if (!(target is Vector3)) {
                var go = target as GameObject;
                if (!go || !go.activeInHierarchy ||
                    (targetId != 0 && (!identity || identity.netId.Value != targetId))) return;
            }
            // ContextualActionGroupData from UNet was pooled and released
            // immediately after the click. Rebuild a live selection now.
            using (var group = new ContextualActionGroupData()) {
                foreach (var actor in actors)
                    if (actor && actor.activeInHierarchy) group.SubjectsUnderSameOrder.Add(actor);
                if (!group.SubjectsUnderSameOrder.Contains(unit.gameObject)) return;
                var previous = replaying;
                replaying = unit;
                try {
                    new ContextualAction(unit.gameObject, group, target, ActionType.Primary, false).Resolve();
                }
                finally { replaying = previous; }
            }
        }
    }

}
