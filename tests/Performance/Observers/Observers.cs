using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using UnityEngine.Networking;

public static class ObserversProbe
{
    static T Empty<T>() {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static readonly GameObject context=Empty<GameObject>();
    static readonly NetworkIdentity owner=Empty<NetworkIdentity>();
    static readonly FieldInfo list=typeof(NetworkIdentity).GetField("m_Observers",BindingFlags.NonPublic|BindingFlags.Instance);
    static readonly MethodInfo send=typeof(NetworkServer).GetMethod("SendToObservers",BindingFlags.NonPublic|BindingFlags.Static);
    static readonly byte[] data={7,5};
    sealed class Packet:MessageBase {}
    static readonly MessageBase message=new Packet();
    static ReadOnlyCollection<NetworkConnection> broadcast;
    static NetworkIdentity selected;
    static List<NetworkConnection> observers;
    static int wraps,mutation;
    static string trace;
    public static bool Equal(object a,object b){return ReferenceEquals(a,b);}
    public static bool Quiet(){return false;}
    public static void Wrap(){wraps++;}
    public static ReadOnlyCollection<NetworkConnection> Connections(){return broadcast;}
    public static NetworkIdentity GetIdentity(GameObject o){
        if(ReferenceEquals(o,null))throw new NullReferenceException();
        return selected;
    }
    static void Check(bool ok){if(!ok)throw new Exception("Observer test failed");}
    sealed class Connection:NetworkConnection {
        public int index;
        public bool success;
        bool Record(string mode){
            trace+=mode+index;
            if(index==0){
                if(mutation==1)observers.Reverse();
                if(mutation==2)list.SetValue(owner,new List<NetworkConnection>{observers[1],observers[2],observers[0]});
                if(mutation==3)observers.RemoveAt(1);
                if(mutation==4)list.SetValue(owner,null);
                mutation=0;
            }
            return success;
        }
        public override bool Send(short type,MessageBase packet){
            Check(type==21 && packet==message);return Record("S");
        }
        public override bool SendByChannel(short type,MessageBase packet,int channel){
            Check(type==21 && packet==message && channel==3);return Record("C");
        }
        public override bool SendUnreliable(short type,MessageBase packet){
            Check(type==21 && packet==message);return Record("U");
        }
        public override bool SendBytes(byte[] bytes,int count,int channel){
            Check(bytes==data && count==2 && channel==3);return Record("B");
        }
    }
    static void Run(int method,int ready,int fail,int variant){
        trace="";
        observers=new List<NetworkConnection>();
        for(int i=0;i<3;i++){
            var c=Empty<Connection>();
            GC.SuppressFinalize(c);
            c.index=i;c.success=(fail&(1<<i))==0;c.isReady=(ready&(1<<i))!=0;
            observers.Add(c);
        }
        selected=variant==5?null:owner;
        if(variant==6)observers.Clear();
        if(variant==7)observers[1]=null;
        list.SetValue(owner,variant==8?null:observers);
        broadcast=observers.AsReadOnly();
        var target=variant==9?null:context;
        mutation=variant;
        bool result=true;
        try{
            switch(method){
                case 0:result=(bool)send.Invoke(null,new object[]{target,(short)21,message});break;
                case 1:result=NetworkServer.SendToReady(target,21,message);break;
                case 2:NetworkServer.SendBytesToReady(target,data,2,3);break;
                case 3:result=NetworkServer.SendUnreliableToReady(target,21,message);break;
                case 4:result=NetworkServer.SendByChannelToReady(target,21,message,3);break;
            }
            trace+=result?" ok":" failed";
        }catch(Exception e){
            var ex=e.InnerException??e;
            if(!(ex is NullReferenceException || ex is ArgumentOutOfRangeException))throw;
            trace+=" "+ex.GetType().Name;
        }
        if(variant==0 && ready==7 && fail==0)Check(trace.EndsWith("2 ok"));
        Console.WriteLine("{0}/{1}/{2}/{3} {4}",method,ready,fail,variant,trace);
    }
    public static void Main(string[] args){
        list.SetValue(owner,null);
        Check(owner.observers==null);
        observers=new List<NetworkConnection>();
        list.SetValue(owner,observers);
        var view=owner.observers;
        Check(!ReferenceEquals(view,owner.observers) && ((IList<NetworkConnection>)view).IsReadOnly);
        observers.Add(null);
        Check(view.Count==1 && wraps==2);
        wraps=0;
        for(int method=0;method<5;method++){
            for(int ready=0;ready<8;ready++)
                for(int fail=0;fail<8;fail++)Run(method,ready,fail,0);
            for(int variant=1;variant<=9;variant++)Run(method,7,0,variant);
        }
        Check(args[0]=="original"?wraps>1000:wraps==0);
        Console.WriteLine("ReadOnlyCollection allocations "+wraps);
    }
}
