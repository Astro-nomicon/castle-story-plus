using System;
using System.Linq;
using System.Runtime.Serialization;
using Brix.Game;
using Brix.Game.AI;
using Brix.IO.Serialization.Contracts;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine;

// Use the game's save-target contract and its private field accessors.
// Isolate the fields from unrelated scene state and stand in for Unity's
// component / object lookup. The new scene has different objects.
static class SaveProbe {
    static readonly DefaultGameContractResolver resolver=new DefaultGameContractResolver("save");
    static readonly JsonSerializerSettings settings=new JsonSerializerSettings{ContractResolver=resolver};
    sealed class SceneReference : JsonConverter {
        public readonly GameObject original=Empty<GameObject>(),loaded=Empty<GameObject>();
        public override bool CanConvert(Type t){return t==typeof(GameObject);}
        public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer){
            Check(ReferenceEquals(value,original),"unexpected reference");
            writer.WriteValue(172);
        }
        public override object ReadJson(JsonReader reader,Type t,object value,JsonSerializer serializer){
            if(reader.TokenType==JsonToken.Null)return null;
            Check(Convert.ToInt32(reader.Value)==172,"bad reference");
            return loaded;
        }
    }
    static T Empty<T>() {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool test,string text) {if(!test)throw new Exception(text);}
    static JsonProperty Field(Type owner,string name,Type type) {
        var contract=(JsonObjectContract)resolver.ResolveContract(owner);
        var field=contract.Properties.Single(p=>p.PropertyName==name);
        Check(field.Readable && field.Writable && !field.Ignored && field.PropertyType==type,name);
        return field;
    }
    static void Main(){
        var rules=Field(typeof(Faction),"CSP_Rules",typeof(int));
        var duty=Field(typeof(Labor),"CSP_Duty",typeof(int));
        var post=Field(typeof(Labor),"CSP_Post",typeof(GameObject));
        var native=Field(typeof(CharacterState),"operable",typeof(GameObject));
        Check(post.PropertyType==native.PropertyType,"post reference type");
        var scene=new SceneReference();
        resolver.ResolveContract(typeof(GameObject)).Converter=scene;
        foreach(var type in new[]{typeof(Faction),typeof(Labor)}){
            var contract=(JsonObjectContract)resolver.ResolveContract(type);
            contract.Converter=null;
            foreach(var p in contract.Properties)
                if(p!=rules && p!=duty && p!=post)p.Ignored=true;
        }
        var f=Empty<Faction>();var w=Empty<Labor>();
        JsonConvert.PopulateObject("{}",f,settings);
        JsonConvert.PopulateObject("{}",w,settings);
        Check((int)rules.ValueProvider.GetValue(f)==0 && (int)duty.ValueProvider.GetValue(w)==0 &&
            post.ValueProvider.GetValue(w)==null,"defaults for absent keys");
        foreach(int job in new[]{0,1,2})foreach(int flags in new[]{0,1,99,203}){
            rules.ValueProvider.SetValue(f,flags);duty.ValueProvider.SetValue(w,job);
            post.ValueProvider.SetValue(w,job==2?scene.original:null);
            var copy=Empty<Faction>();var unit=Empty<Labor>();
            JsonConvert.PopulateObject(JsonConvert.SerializeObject(f,settings),copy,settings);
            JsonConvert.PopulateObject(JsonConvert.SerializeObject(w,settings),unit,settings);
            Check((int)rules.ValueProvider.GetValue(copy)==flags,"rules");
            Check((int)duty.ValueProvider.GetValue(unit)==job,"duty");
            Check(ReferenceEquals(post.ValueProvider.GetValue(unit),job==2?scene.loaded:null),"post");
        }
        Console.WriteLine("PASS save contract: CSP_Rules, CSP_Duty, CSP_Post, 12 JSON round trips and defaults");
    }
}
