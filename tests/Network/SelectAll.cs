using System;
using System.Collections.Generic;
using Brix.Game;
using Brix.Game.AI;
using Brix.Game.AI.Damage;
using Brix.UI.GameSelector;
using UnityEngine;
using UnityEngine.Networking;

// Clients see the same unit registry but keep separate selectors and cameras.
// Unit ownership follows Affiliation.BelongsToMe (OwnerSyncList membership).
namespace UnityEngine {
    public class MonoBehaviour {
        public static implicit operator bool(MonoBehaviour value){return value!=null;}
        public static T FindObjectOfType<T>() where T:class{return null;}
        public GameObject gameObject;
        public T GetComponent<T>() where T:MonoBehaviour{return gameObject.GetComponent<T>();}
    }
    public class GameObject {
        public static implicit operator bool(GameObject value){return value!=null;}
        public bool activeInHierarchy=true,selectable=true;
        public Faction faction;
        public Transform transform=new Transform();
        readonly Dictionary<Type,MonoBehaviour> parts=new Dictionary<Type,MonoBehaviour>();
        public T AddComponent<T>() where T:MonoBehaviour,new(){
            var part=new T{gameObject=this};parts.Add(typeof(T),part);return part;
        }
        public T GetComponent<T>() where T:MonoBehaviour{
            MonoBehaviour part;parts.TryGetValue(typeof(T),out part);return (T)part;
        }
    }
    public class Transform {public Vector3 position;}
    static class Time {public static float realtimeSinceStartup;}
    static class Input {
        public static KeyCode down,held;
        public static bool anyKeyDown {get{return down!=KeyCode.None;}}
        public static bool GetKeyDown(KeyCode key){return key==down;}
        public static bool GetKey(KeyCode key){return key==held;}
    }
}
namespace UnityEngine.Networking {
    class NetworkIdentity:MonoBehaviour {public NetworkInstanceId netId;}
    static class ClientScene {
        public static readonly Dictionary<uint,GameObject> objects=new Dictionary<uint,GameObject>();
        public static GameObject FindLocalObject(NetworkInstanceId id){return objects[id.Value];}
    }
}
namespace Brix.Game {
    public class User:MonoBehaviour {
        public static User LocalUser;
        public Faction faction;
        public UIGameSelector selector=new GameObject().AddComponent<UIGameSelector>();
        public Brix.Input.CameraScript camera=new Brix.Input.CameraScript();
        public User(Faction team){faction=team;team.owners.Add(this);}
    }
    public class Faction:MonoBehaviour {
        public bool NetworkIsSpectator;
        public readonly List<User> owners=new List<User>();
    }
    static class Affiliation {
        public static bool BelongsToMe(GameObject unit){return unit.faction.owners.Contains(User.LocalUser);}
    }
}
namespace Brix.Game.AI {class Labor:MonoBehaviour {}}
namespace Brix.Game.AI.Damage {class BricktronDamageReceiver:MonoBehaviour {public int CurrentHP=10;}}
namespace Brix.Input {
    public class CameraScript:MonoBehaviour {
        public static CameraScript Instance {get{return User.LocalUser.camera;}}
        public bool isActiveAndEnabled=true,editorCamera,FPSmode,timelapseActivated;
        public int moves;
        public void LookAt(Vector3 center){moves++;}
    }
    enum InputMode {command}
    static class InputModeController {
        public static InputMode DefaultMode=InputMode.command;
        public static InputMode GetCurrentMode(){return DefaultMode;}
    }
    static class ControlContext {public static bool ContextIsActive(string key){return false;}}
}
namespace Brix.Shell {class GameShell:MonoBehaviour {public static bool AllowKeyboardActivation;public bool visible;}}
namespace Brix.UI.GameSelector {
    public enum SelectionTrackID {Command}
    public enum SelectionType {Unit}
    public class UIGameSelector:MonoBehaviour {
        public static UIGameSelector instance {get{return User.LocalUser.selector;}}
        public readonly List<GameObject> picked=new List<GameObject>();
        public int changes;
        public static bool IsSelectable(GameObject unit){return unit.selectable;}
        public static bool IsSelected(GameObject unit){return instance.picked.Contains(unit);}
        public static void UnselectEverything(object dummy){instance.picked.Clear();}
        public static void Select(List<GameObject> units){instance.changes++;instance.picked.AddRange(units);}
        public static void GetSelectedOfType(ref List<GameObject> units,SelectionType type){units.AddRange(instance.picked);}
        public static void GetSelectedInTrack(ref List<GameObject> units,SelectionTrackID track){units.AddRange(instance.picked);}
    }
}
static class UnitBars {
    public static readonly List<BricktronDamageReceiver> Units=new List<BricktronDamageReceiver>();
    public static bool Typing(){return false;}
}
static class PlusSettings {public static bool IsOpen;}
class GroupLabels:MonoBehaviour {public void Set(List<uint>[] slots){}}
static class GroupSave {
    public class Packet {public List<uint> ids,masks;}
    public static int edits;
    public static void Changed(int digit,List<uint> ids){edits++;}
}
class SelectAllProbe {
    static GameObject Spawn(Faction team,bool worker=true){
        var unit=new GameObject{faction=team};
        if(worker)unit.AddComponent<Labor>();
        uint id=(uint)ClientScene.objects.Count+1;
        unit.AddComponent<NetworkIdentity>().netId=new NetworkInstanceId(id);
        ClientScene.objects.Add(id,unit);
        UnitBars.Units.Add(unit.AddComponent<BricktronDamageReceiver>());
        return unit;
    }
    static void Press(User user,KeyCode key,KeyCode held=KeyCode.None){
        User.LocalUser=user;
        Input.down=key;Input.held=held;
        Time.realtimeSinceStartup+=.01f;
        BricktronGroups.Tick();
    }
    static void Expect(User user,params GameObject[] wanted){
        var actual=user.selector.picked;
        if(actual.Count!=wanted.Length || !new HashSet<GameObject>(actual).SetEquals(wanted))
            throw new Exception("Unexpected local selection, expected "+wanted.Length+", got "+actual.Count);
    }
    static void Main(){
        var team=new Faction();
        var host=new User(team);
        var peer=new User(team);
        var ally=new User(new Faction());
        var enemy=new User(new Faction());
        var observer=new User(new Faction{NetworkIsSpectator=true});
        var a=Spawn(team);
        var b=Spawn(team);
        var alliedUnit=Spawn(ally.faction);
        var hostileUnit=Spawn(enemy.faction);
        Spawn(team).selectable=false;
        Spawn(team).activeInHierarchy=false;
        Spawn(team).GetComponent<BricktronDamageReceiver>().CurrentHP=0;
        Spawn(team,false);
        UnitBars.Units.Add(null);
        // A stale owner entry must not grant control after spectating.
        team.owners.Add(observer);
        Press(observer,KeyCode.F2);Expect(observer);
        Press(ally,KeyCode.F2);Expect(ally,alliedUnit);
        Press(enemy,KeyCode.F2);Expect(enemy,hostileUnit);
        host.selector.picked.Add(a);peer.selector.picked.Add(b);
        Press(host,KeyCode.Alpha2,KeyCode.LeftControl);
        Press(peer,KeyCode.Alpha2,KeyCode.LeftControl);
        Press(host,KeyCode.Alpha2);
        Press(host,KeyCode.F2);Expect(host,a,b);Expect(peer,b);
        int changes=host.selector.changes;
        Press(host,KeyCode.F2);Expect(host,a,b);
        if(changes!=host.selector.changes)throw new Exception("Duplicate selection");
        Press(peer,KeyCode.F2);Expect(peer,a,b);Expect(host,a,b);
        Press(host,KeyCode.Alpha2);Expect(host,a);Expect(peer,a,b);
        Press(peer,KeyCode.Alpha2);Expect(peer,b);Expect(host,a);
        if(host.camera.moves!=0 || peer.camera.moves!=0 || GroupSave.edits!=2)
            throw new Exception("F2 moved a camera or rewrote a group");
        Press(host,KeyCode.Alpha2);
        if(host.camera.moves!=1 || peer.camera.moves!=0)throw new Exception("Double tap isolation");
        b.faction=enemy.faction;
        Press(peer,KeyCode.F2);Expect(peer,a);
        Press(enemy,KeyCode.F2);Expect(enemy,hostileUnit,b);
        Console.WriteLine("PASS F2 shared owners, private groups and cameras, ally, enemy, spectator, unavailable units and ownership transfer");
    }
}
