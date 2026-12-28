using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.Networking;

// Use the runtime DLL from the package, including the actual Unity network codec.
static class Groups {
    const BindingFlags Internal=BindingFlags.NonPublic|BindingFlags.Static;
    const BindingFlags Field=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly Type Packet=typeof(GroupSave).GetNestedType("Packet",BindingFlags.NonPublic);
    static readonly MethodInfo Read=typeof(GroupSave).GetMethod("Read",Internal);
    static readonly MethodInfo Write=typeof(GroupSave).GetMethod("Write",Internal);
    static int Mask(string data,string owner) {
        return (int)Read.Invoke(null,new object[]{data,owner});
    }
    static string With(string data,string owner,int mask) {
        return (string)Write.Invoke(null,new object[]{data,owner,mask});
    }
    static void Check(bool valid,string why) {
        if(!valid) throw new Exception(why);
    }
    static MessageBase NewPacket() { return (MessageBase)Activator.CreateInstance(Packet,true); }
    static List<T> Values<T>(MessageBase message,string field) {
        return (List<T>)Packet.GetField(field,Field).GetValue(message);
    }
    static void RoundTrip(byte digit,int count) {
        var source=NewPacket();
        var key=Packet.GetField("digit",Field);
        key.SetValue(source,digit);
        var ids=Values<uint>(source,"ids");
        var masks=Values<ushort>(source,"masks");
        for(int i=0;i<count;i++) {
            ids.Add((uint)(519+i*73));
            if(digit==10) masks.Add((ushort)(1+(i*17)%1023));
        }
        var writer=new NetworkWriter();
        source.Serialize(writer);
        var bytes=writer.ToArray();
        Check(bytes.Length==3+count*(digit==10?6:4),"payload size");
        var result=NewPacket();
        var reader=new NetworkReader(bytes);
        result.Deserialize(reader);
        Check((byte)key.GetValue(result)==digit && reader.Position==bytes.Length,"framing");
        var wire=new NetworkWriter();
        wire.StartMessage(24872);
        source.Serialize(wire);
        wire.FinishMessage();
        var padded=wire.ToArray();
        Array.Resize(ref padded,padded.Length+347);
        var fragment=new NetworkReader(padded);
        fragment.ReadUInt32();
        NewPacket().Deserialize(fragment);
        Check(fragment.Position==bytes.Length+4,"fragment framing");
        padded[0]^=1;
        fragment=new NetworkReader(padded);
        fragment.ReadUInt32();
        try { NewPacket().Deserialize(fragment);throw new Exception("invalid fragment size"); }
        catch(FormatException){}
        var otherIds=Values<uint>(result,"ids");
        var otherMasks=Values<ushort>(result,"masks");
        for(int i=0;i<count;i++){
            Check(ids[i]==otherIds[i],"unit");
            if(digit==10)Check(masks[i]==otherMasks[i],"mask");
        }
    }
    static void Reject(params byte[] data) {
        try{NewPacket().Deserialize(new NetworkReader(data));}
        catch(FormatException){return;}
        throw new Exception("accepted invalid group data");
    }
    static void Main() {
        var digits=typeof(GroupLabels).GetMethod("Digits",Internal);
        for(int i=0;i<1024;i++) {
            string data=With(With(null,"first",i),"second",1023-i);
            Check(Mask(data,"first")==i && Mask(data,"second")==1023-i,"overlap");
            Check(Mask(data,"third")==0,"owner separation");
            data=With(data,"first",0);
            Check(Mask(data,"first")==0 && Mask(data,"second")==1023-i,"replacement");
            Check(With(data,"second",0)==null,"empty record");
            string text=(string)digits.Invoke(null,new object[]{i});
            string wanted="";
            foreach(char c in "1234567890") if((i&(1<<(c-'0')))!=0) wanted+=(wanted.Length==0?"":"\u00b7")+c;
            Check(text==wanted,"digits");
        }
        foreach(string value in new[]{null,"","|solo=400","|solo=01","|solo=zzz","|solo=0111","|notsolo=123"})
            Check(Mask(value,"solo")==0,"old or invalid save");
        for(byte d=0;d<=10;d++) foreach(int n in new[]{1,100,500}) RoundTrip(d,n);
        Reject();Reject(1,1);Reject(1,1,0,7);Reject(1,1,0,7,0,0,0,42);
        Reject(12,1,0);Reject(10,0,0);Reject(1,245,1);Reject(1,1,0,0,0,0,0);
        Reject(1,2,0,1,0,0,0,1,0,0,0);Reject(10,1,0,1,0,0,0,0,4);
        Console.WriteLine("PASS 1024 masks, owner separation, labels, old saves, 33 group packet round trips and malformed data");
    }
}
