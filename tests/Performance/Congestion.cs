using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Brix.Engine;
using Brix.Game.AI;
using UnityEngine;

public static class CongestionProbe
{
    static T Blank<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static readonly DestinationResolver resolver=Blank<DestinationResolver>();
    static readonly DestinationRepathSearch search=Blank<DestinationRepathSearch>();
    static readonly DestinationIterator iterator=Blank<DestinationIterator>();
    static readonly List<WalkNode> nodes=new List<WalkNode>();
    static readonly Dictionary<WalkNode,int> cells=new Dictionary<WalkNode,int>();
    static bool success;
    static int join,requests,releases,attempts,reads,verified;

    public static XYZ Destination(object self,bool through) {return new XYZ(join,0,0);}
    public static DestinationRepathSearch Reserve(){return search;}
    public static DestinationRepathSearch Init(DestinationRepathSearch s,object owner,XYZ target,bool through,bool climb){return s;}
    public static bool Search(DestinationRepathSearch s){attempts++;return success;}
    public static void Release(DestinationRepathSearch s){if(s!=search)throw new Exception("release");releases++;}
    public static void Request(){requests++;}
    public static XYZ Target(object s){return new XYZ(join,0,0);}
    public static DestinationIterator Iterator(object s){return iterator;}
    public static WalkNode Read(DestinationIterator it,int i){reads++;return it.GetNth(i);}
    public static Vector3 Position(WalkNode n){return new Vector3(cells[n],0,0);}
    public static XYZ Cell(Vector3 pos){return new XYZ((int)pos.x,0,0);}
    public static WalkNode NewNode(){return Blank<WalkNode>();}
    public static void Contact(List<WalkNode> result){var n=NewNode();cells[n]=join;result.Add(n);}
    public static void Copy(WalkNode to,WalkNode from){cells[to]=cells[from];}
    public static void Verify(List<WalkNode> result){
        verified++;
        int first=nodes.FindIndex(n=>cells[n]==join);
        if(first<0 || result.Count!=nodes.Count-first)throw new Exception("contact");
        for(int i=0;i<result.Count;i++)
            if(cells[result[i]]!=cells[nodes[first+i]])throw new Exception("tail");
    }

    public static void Main(string[] args){
        bool patched=args[0]=="patched";
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var buffer=new List<WalkNode>();
        typeof(DestinationIterator).GetField("Nodes",flags).SetValue(iterator,buffer);
        var pending=typeof(DestinationIterator).GetField("NodesEnumerator",flags);
        for(int i=0;i<100;i++)
            if(resolver.RepathMoveNext(i%2==0,i%3==0))throw new Exception("search failure");
        if(requests!=(patched?0:300) || releases!=100 || attempts!=100)throw new Exception("pool balance");
        Console.WriteLine(args[0]+": 100 failed searches, "+requests+" collection requests");
        success=true;
        requests=0;
        for(int round=0;round<2;round++){
            reads=0;
            for(int index=0;index<100;index++){
                cells.Clear();nodes.Clear();buffer.Clear();
                for(int i=0;i<100;i++){
                    var node=NewNode();
                    cells[node]=round==0?i:i%31;
                    nodes.Add(node);
                }
                join=cells[nodes[index]];
                pending.SetValue(iterator,nodes.GetEnumerator());
                if(!resolver.RepathMoveNext(false,true) || buffer.Count!=100 ||
                    pending.GetValue(iterator)!=null)throw new Exception("iterator");
            }
            if(reads!=(patched?(round==0?15150:20200):40200))throw new Exception("GetNth calls: "+reads);
            Console.WriteLine(args[0]+": 100 "+(round==0?"unique":"looped")+" paths, "+reads+" GetNth calls");
        }
        if(requests!=600 || releases!=300 || attempts!=300 || verified!=200)throw new Exception("search balance");
        join=-1;
        if(resolver.RepathMoveNext(false,false) || requests!=603 || releases!=301 || attempts!=301 || verified!=200)
            throw new Exception("missing destination");
    }
}
