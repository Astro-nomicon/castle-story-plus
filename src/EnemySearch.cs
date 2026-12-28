using System;
using UnityEngine;
using Brix.Game.AI;
using Brix.Game.Components.Tracking;

// A search lives for one call to LaborInstinct.FightableEnemy. Only the empty
// buffer is reused. A nested call cannot invalidate an outer iteration.
public sealed class EnemySearch : IDisposable
{
    struct Candidate {
        public GameObject unit;
        public float distance;
    }

    [ThreadStatic] static EnemySearch spare;
    Candidate[] items=new Candidate[16];
    int[] winners=new int[32];
    int count;
    int current=-1;

    private EnemySearch() {}

    public static EnemySearch Begin(Labor labor,int range)
    {
        // Same layers as Labor.GetClosestEnemies. AllVisibleFor runs the same
        // collision, faction, invulnerability and vision filters as the sorted query.
        var layers=labor.Occupation.CurrentOccupation==Occupation.Type.Archer ?
            TrackingLayer.Character :
            TrackingLayer.Character | TrackingLayer.Structure | TrackingLayer.Crystal;
        var tracker=labor.enemyTracker;
        var query=tracker.AllVisibleFor(layers,range);
        var result=Rent();
        try {
            if(query.current.isSome){
                var origin=tracker.transform.position;
                do {
                    var unit=query.current.value;
                    result.Add(unit,Vector3.Distance(origin,unit.transform.position));
                    query.Skip();
                } while(query.current.isSome);
            }
        } finally {query.Dispose();}
        return result;
    }

    static EnemySearch Rent()
    {
        var result=spare ?? new EnemySearch();
        spare=null;
        return result;
    }

    void Add(GameObject unit,float distance)
    {
        if(count==items.Length)Array.Resize(ref items,count*2);
        items[count++]=new Candidate{unit=unit,distance=distance};
    }

    // Keep Smooth.OrderBy's stable order, including rounded distances.
    int Nearer(int a,int b)
    {
        if(a<0)return b;
        if(b<0)return a;
        int cmp=items[a].distance.CompareTo(items[b].distance);
        return cmp<0 || (cmp==0 && a<b) ? a : b;
    }

    public GameObject Current {get{return items[current].unit;}}

    public bool MoveNext()
    {
        if(count==0)return false;
        if(current<0){
            // Leaves are the original indices. The first target costs n-1
            // comparisons. AttackOnSight can end the search right here.
            if(winners.Length<count*2)winners=new int[items.Length*2];
            for(int i=0;i<count;i++)winners[count+i]=i;
            for(int i=count-1;i>0;i--)winners[i]=Nearer(winners[2*i],winners[2*i+1]);
        }else{
            // Only the path from the previous winner to the root changes.
            int i=count+current;
            winners[i]=-1;
            while(i>1){
                i/=2;
                winners[i]=Nearer(winners[2*i],winners[2*i+1]);
            }
        }
        current=winners[1];
        if(current>=0)return true;
        Clear();
        return false;
    }

    void Clear()
    {
        Array.Clear(items,0,count);
        count=0;
        current=-1;
    }

    public void Dispose()
    {
        if(count!=0)Clear();
        spare=this;
    }
}
