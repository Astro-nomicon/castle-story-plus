using System;
using UnityEngine;
using UnityEngine.Networking;
using System.Reflection;
public class Probe {
    static void Check(bool success){if(!success)throw new Exception("round trip failed");}
    public static void Main(){
        Type type=typeof(BallistaNetwork).GetNestedType("OrderPacket", BindingFlags.NonPublic);
        foreach (var order in Enum.GetValues(type.GetField("order").FieldType)){
            var msg=(MessageBase)Activator.CreateInstance(type,true);
            type.GetField("order").SetValue(msg,order);
            type.GetField("weapon").SetValue(msg,new NetworkInstanceId(85127));
            type.GetField("user").SetValue(msg,new NetworkInstanceId(18));
            type.GetField("unit").SetValue(msg,new NetworkInstanceId(967));
            type.GetField("point").SetValue(msg,new Vector3(7,123.5f,-45));
            type.GetField("normal").SetValue(msg,new Vector3(0,1,0));
            var writer=new NetworkWriter();
            msg.Serialize(writer);
            var data=writer.ToArray();
            var reader=new NetworkReader(data);
            var other=(MessageBase)Activator.CreateInstance(type,true);
            other.Deserialize(reader);
            Check(reader.Position==data.Length);
            byte[] extra=new byte[data.Length+1];
            Array.Copy(data,extra,data.Length);
            try{
                ((MessageBase)Activator.CreateInstance(type,true)).Deserialize(new NetworkReader(extra));
                throw new Exception("accepted trailing order bytes");
            }catch(FormatException){}
            foreach(string name in new[]{"user","weapon","order","unit","point","normal"}){
                if(name=="unit" && order.ToString()!="Track")continue;
                if((name=="point"||name=="normal") && order.ToString()!="Point")continue;
                var field=type.GetField(name);
                Check(field.GetValue(msg).Equals(field.GetValue(other)));
            }
            Console.WriteLine("{0} OK ({1} bytes)",order,data.Length);
        }
        Console.WriteLine("PASS all ballista orders and rejection of trailing bytes");
    }
}
