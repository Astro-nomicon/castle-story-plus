$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '..\..\src\ForestGrowth.cs'
# Exercise the product scheduler independently of the time a live unit
# spends crossing a test cell. The simulated world has four soil tiles.
Add-Type -TypeDefinition ((Get-Content $file -Raw)+@'

namespace Brix.Engine {
    public struct XYZ {
        public int x;
        public static implicit operator XYZ(int n){return new XYZ{x=n};}
    }
}
namespace UnityEngine {
    public static class Time {public static float time;}
    public class MonoBehaviour {
        public static implicit operator bool(MonoBehaviour m){return m!=null;}
    }
}
namespace UnityEngine.Networking {public static class NetworkServer {public static bool active=true;}}
namespace Brix.Legacy {
    public class TreeRegistry : MonoBehaviour {
        public static TreeRegistry Instance=new TreeRegistry();
        public TreeRegistry gameObject {get{return this;}}
        public ForestGrowth host;
        public T AddComponent<T>() where T:MonoBehaviour,new(){
            var value=new T();
            host=(ForestGrowth)(object)value;
            return value;
        }
    }
}
public class ForestClock {
    public static double elapsed;
    public double Advance(){return elapsed;}
    public void Reset(){}
}
public class ForestNetwork {
    public void Change(XYZ p,int stage){}
    public void Forget(XYZ p){}
    public bool Young(XYZ p){return false;}
    public void SendPending(){}
    public void Clear(){}
}
public sealed partial class ForestGrowth {
    public void SimulateLoading(bool value){loading=value;}
}
public class ForestSeedlings {
    public static int[] stage={-1,-1,-1,-1};
    public void Set(XYZ p,int n){stage[p.x]=n;}
    public void Remove(XYZ p){stage[p.x]=-1;}
    public void Draw(){}
    public void Dispose(){}
}
public class ForestTree {
    public const int FullSize=15;
    public static int[] size={-1,-1,-1,-1};
    public static int occupied=-1,excavated=-1;
    public bool Intact=true;
    int tile;
    public static bool Prepare(XYZ p,out bool uprooting){
        uprooting=false;
        return !ForestGrowth.IsYoung(p) && size[p.x]<0;
    }
    public static bool SeedIntact(XYZ p){return p.x!=excavated;}
    public static bool Sprout(XYZ p,out ForestTree tree){
        tree=null;
        if(p.x==occupied)return false;
        tree=new ForestTree{tile=p.x};
        size[p.x]=0;
        return true;
    }
    public bool TryGrow(int next){
        if(tile==occupied)return false;
        size[tile]=next;
        return true;
    }
}
public static class TestGrowth {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Tick(double hours){
        Time.time+=1;
        ForestClock.elapsed=hours;
        typeof(ForestGrowth).GetMethod("LateUpdate",System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance).Invoke(TreeRegistry.Instance.host,null);
    }
    public static string Run(){
        bool stump;
        var stage=ForestSeedlings.stage;
        var size=ForestTree.size;
        for(int i=0;i<3;i++)Check(ForestGrowth.TrySow(i,out stump),"sow");
        Tick(0);
        TreeRegistry.Instance.host.SimulateLoading(true);
        Tick(24);
        Check(stage[0]==0 && size[0]<0,"aged during map load");
        TreeRegistry.Instance.host.SimulateLoading(false);
        Tick(2.99);
        Check(stage[0]==0,"sprouted early");
        Tick(.01);
        Check(stage[0]==1,"no sprout at 3 hours");
        Tick(3);
        Check(stage[0]==2,"no seedling at 6 hours");
        Tick(3);
        Check(stage[0]==3 && stage[1]==3,"missed transition");
        Check(ForestGrowth.TrySow(3,out stump),"late sow");
        Tick(0);
        ForestTree.occupied=0;
        ForestTree.excavated=2;
        Tick(3);
        Check(stage[0]==3 && size[0]<0 && ForestGrowth.IsYoung(0),"trunk inside worker");
        Check(stage[1]<0 && size[1]==0 && stage[3]==1,"independent clocks");
        Check(stage[2]<0 && !ForestGrowth.IsYoung(2),"missing soil");
        Tick(11.875);
        Check(size[1]==12 && ForestGrowth.IsYoung(1),"mature before one day");
        Tick(.125);
        Check(stage[0]==3 && size[0]<0 && size[1]==15 && size[3]==4,"blocked grove");
        Check(!ForestGrowth.TrySow(0,out stump),"duplicate while blocked");
        ForestTree.occupied=3;
        Tick(0);
        Check(size[0]==15 && stage[0]<0 && !ForestGrowth.IsYoung(0),"catch up after clearing");
        Tick(9);
        Check(size[3]==4 && ForestGrowth.IsYoung(3),"grew through obstruction");
        ForestTree.occupied=-1;
        Tick(0);
        Check(size[3]==15 && !ForestGrowth.IsYoung(3) && size[2]<0,"failed to recover");
        return "PASS independent ages, occupied seed and trunk, catching up, terrain removal";
    }
}
'@)
[TestGrowth]::Run()
