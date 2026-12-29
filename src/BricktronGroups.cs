using System.Collections.Generic;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.Input;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.Networking;

// The selector owns only the current match's IDs. Saved membership lives
// on each worker, so a new match can use completely different IDs.
public sealed class BricktronGroups : MonoBehaviour {
    const float DoubleTapSeconds=.35f;
    readonly List<uint>[] slots=new List<uint>[10];
    List<GameObject> selection=new List<GameObject>(100);
    int lastSlot=-1;
    float lastTime;
    GroupLabels labels;

    internal static void Restore(GroupSave.Packet packet) {
        var selector=UIGameSelector.instance;
        if(!selector) return;
        var groups=selector.GetComponent<BricktronGroups>();
        if(!groups) groups=selector.gameObject.AddComponent<BricktronGroups>();
        for(int digit=0;digit<10;digit++) {
            var ids=groups.slots[digit];
            if(ids!=null) ids.Clear();
            for(int i=0;i<packet.ids.Count;i++) {
                if((packet.masks[i] & (1<<digit))==0) continue;
                if(ids==null) groups.slots[digit]=ids=new List<uint>();
                ids.Add(packet.ids[i]);
            }
        }
        groups.lastSlot=-1;
        groups.UpdateLabels();
    }

    void UpdateLabels() {
        if(!labels) labels=GetComponent<GroupLabels>();
        if(!labels) labels=gameObject.AddComponent<GroupLabels>();
        labels.Set(slots);
    }

    public static void Tick() {
        if(!Input.anyKeyDown) return;
        bool all=Input.GetKeyDown(KeyCode.F2);
        int digit=0;
        if(!all) {
            while(digit<10 && !Input.GetKeyDown(KeyCode.Alpha0+digit)) ++digit;
            if(digit==10) return;
        }
        var selector=UIGameSelector.instance;
        if(!selector || !User.LocalUser || InputModeController.DefaultMode!=InputMode.command ||
           InputModeController.GetCurrentMode()!=InputMode.command ||
           ControlContext.ContextIsActive("Menu") || ControlContext.ContextIsActive("Chat") ||
           PlusSettings.IsOpen || UnitBars.Typing() ||
           Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) return;
        var cameraRig=CameraScript.Instance;
        if(!cameraRig || !cameraRig.isActiveAndEnabled || cameraRig.editorCamera ||
           cameraRig.FPSmode || cameraRig.timelapseActivated) return;
        if(Brix.Shell.GameShell.AllowKeyboardActivation) {
            var shell=FindObjectOfType<Brix.Shell.GameShell>();
            if(shell && shell.visible) return;
        }
        bool assign=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool append=Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if(assign && append) return;
        if(all && (assign || append || !User.LocalUser.faction || User.LocalUser.faction.NetworkIsSpectator)) return;
        var groups=selector.GetComponent<BricktronGroups>();
        if(!groups) {
            if(!all && !assign && !append) return;
            groups=selector.gameObject.AddComponent<BricktronGroups>();
        }
        if(all) groups.SelectAll();
        else groups.Press(digit,assign,append,cameraRig);
    }

    static bool Available(GameObject unit) {
        if(!unit || !unit.activeInHierarchy || !unit.GetComponent<Labor>() ||
           !Affiliation.BelongsToMe(unit) || !UIGameSelector.IsSelectable(unit)) return false;
        var health=unit.GetComponent<BricktronDamageReceiver>();
        return health && health.CurrentHP>0;
    }

    static bool Despawned(uint id) {
        return !ClientScene.FindLocalObject(new NetworkInstanceId(id));
    }

    // The full registry includes off-screen units even when bars are hidden.
    // Recheck local control on each press, including shared factions.
    void SelectAll() {
        lastSlot=-1;
        try {
            UIGameSelector.GetSelectedInTrack(ref selection,SelectionTrackID.Command);
            int previous=selection.Count;
            selection.Clear();
            bool same=true;
            var units=UnitBars.Units;
            for(int i=0;i<units.Count;i++) {
                var hp=units[i];
                if(!hp) continue;
                var unit=hp.gameObject;
                if(!Available(unit)) continue;
                selection.Add(unit);
                if(same && !UIGameSelector.IsSelected(unit)) same=false;
            }
            if(selection.Count==0 || (same && previous==selection.Count)) return;
            UIGameSelector.UnselectEverything(null);
            UIGameSelector.Select(selection);
        } finally {
            selection.Clear();
        }
    }

    void Store(int digit,bool append) {
        UIGameSelector.GetSelectedOfType(ref selection,SelectionType.Unit);
        var ids=slots[digit];
        bool first=true;
        foreach(var unit in selection) {
            if(!Available(unit)) continue;
            var identity=unit.GetComponent<NetworkIdentity>();
            if(!identity || identity.netId.Value==0) continue;
            // An empty selection or a building must not erase a saved group.
            if(first) {
                if(ids==null) slots[digit]=ids=new List<uint>();
                else if(append) ids.RemoveAll(Despawned);
                else ids.Clear();
                first=false;
            }
            uint id=identity.netId.Value;
            if(!ids.Contains(id)) ids.Add(id);
        }
        if(!first) {
            UpdateLabels();
            GroupSave.Changed(digit,ids);
        }
    }

    void Press(int digit,bool assign,bool append,CameraScript cameraRig) {
        float now=Time.realtimeSinceStartup;
        bool focus=digit==lastSlot && now-lastTime<=DoubleTapSeconds;
        lastSlot=-1;
        try {
            if(assign || append) {
                Store(digit,append);
                return;
            }
            var ids=slots[digit];
            if(ids==null) return;
            int previousCount=0;
            bool unchanged=focus;
            if(focus) {
                UIGameSelector.GetSelectedInTrack(ref selection,SelectionTrackID.Command);
                previousCount=selection.Count;
                selection.Clear();
            }
            Vector3 center=Vector3.zero;
            foreach(uint id in ids) {
                var unit=ClientScene.FindLocalObject(new NetworkInstanceId(id));
                if(!Available(unit)) continue;
                selection.Add(unit);
                center+=unit.transform.position;
                if(unchanged && !UIGameSelector.IsSelected(unit)) unchanged=false;
            }
            if(selection.Count==0) return;
            // A second selection would replay the units' acknowledgement.
            if(!unchanged || previousCount!=selection.Count) {
                UIGameSelector.UnselectEverything(null);
                UIGameSelector.Select(selection);
            }
            if(focus) cameraRig.LookAt(center/selection.Count);
            else { lastSlot=digit; lastTime=now; }
        } finally {
            selection.Clear();
        }
    }
}
