using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using I=Mono.Cecil.Cil.Instruction;
using O=Mono.Cecil.Cil.OpCodes;
internal static class MacePatch {
 static void Before(MethodDefinition m,I at,params I[] code){var il=m.Body.GetILProcessor();foreach(var op in code)il.InsertBefore(at,op);}
 static void End(MethodDefinition m,params I[] code){
  var tail=m.Body.Instructions.Last();if(tail.OpCode!=O.Ret)throw new InvalidDataException(m.Name);
  tail.OpCode=O.Nop;var il=m.Body.GetILProcessor();foreach(var i in code)il.Append(i);il.Emit(O.Ret);
 }
 static TypeReference Local(ModuleDefinition m,AssemblyNameReference asm,TypeReference t){
  var g=t as GenericInstanceType;
  if(g!=null){
   for(int i=0;i<g.GenericArguments.Count;i++)g.GenericArguments[i]=Local(m,asm,g.GenericArguments[i]);
   return g;
  }
  return t.Scope==asm ? m.GetType(t.FullName) : t;
 }
 public static void Apply(ModuleDefinition a,ModuleDefinition r){
   Func<string,TypeDefinition> type=n=>a.GetTypes().Single(t=>t.Name==n);
   Func<string,string,MethodDefinition> method=(t,n)=>type(t).Methods.Single(m=>m.Name==n);
   Func<string,I> call=n=>I.Create(O.Call,a.ImportReference(r.GetType("MaceKit").Methods.Single(m=>m.Name==n)));
   var tool=a.GetType("Tool");
   var access=MethodAttributes.Public|MethodAttributes.HideBySig|MethodAttributes.SpecialName;
   var readKind=new MethodDefinition("get_MaceKitPart",access,a.TypeSystem.Int32);
   var writeKind=new MethodDefinition("set_MaceKitPart",access,a.TypeSystem.Void);
   writeKind.Parameters.Add(new ParameterDefinition("value",ParameterAttributes.None,a.TypeSystem.Int32));
   tool.Methods.Add(readKind);tool.Methods.Add(writeKind);
   var getter=readKind.Body.GetILProcessor();getter.Emit(O.Ldarg_0);getter.Append(call("SaveKind"));getter.Emit(O.Ret);
   var setter=writeKind.Body.GetILProcessor();setter.Emit(O.Ldarg_0);setter.Emit(O.Ldarg_1);setter.Append(call("LoadKind"));setter.Emit(O.Ret);
   var marker=new PropertyDefinition("MaceKitPart",PropertyAttributes.None,a.TypeSystem.Int32){GetMethod=readKind,SetMethod=writeKind};
   var json=tool.Fields.Single(f=>f.Name=="Magical").CustomAttributes.Single(x=>x.AttributeType.Name=="JsonPropertyAttribute");
   marker.CustomAttributes.Add(new CustomAttribute(json.Constructor,json.GetBlob()));
   tool.Properties.Add(marker);
   var fighters=a.GetType("Brix.Game.AI.Project").Methods.Single(x=>x.Name=="lua_GetFightersInfo");
   var loops=fighters.Body.Instructions.Where(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_CurrentJob").ToArray();
   if(loops.Length!=2)throw new InvalidDataException("Unexpected fighter list");
   for(int j=0;j<2;j++){
    var loadUnit=loops[j].Previous.Previous;
    var unit=loadUnit.Operand as VariableDefinition;
    if(unit==null || unit.VariableType.Name!="Labor")throw new InvalidDataException("Expected Labor");
    Before(fighters,loadUnit,I.Create(O.Ldloc_0),I.Create(O.Ldloc,unit),I.Create(O.Ldc_I4,j),call("CountFighter"));
   }
   var e=type("LuaRecipe");var example=e.Fields.Single(x=>x.Name=="KnightKit");
   if(e.Fields.Where(x=>x.HasConstant).Max(x=>Convert.ToInt32(x.Constant))!=36)throw new InvalidDataException("LuaRecipe version");
   int val=PlusRecipes.Mace;
   foreach(string s in new[]{"Mace","WarBelt","WarBoots","MaceKit"})e.Fields.Add(new FieldDefinition(s,example.Attributes,e){Constant=val++});
   End(method("CookBook",".cctor"),call("Register"));
   End(method("LuaCrafting","MapRecipes"),I.Create(O.Ldarg_0),I.Create(O.Ldind_Ref),I.Create(O.Ldarg_1),I.Create(O.Ldind_Ref),call("Map"));
   var kits=method("LuaCrafting",".cctor");
   var add=kits.Body.Instructions.First(x=>x.OpCode==O.Callvirt);

   Before(kits,kits.Body.Instructions.First(x=>x.OpCode==O.Ldloc_0),I.Create(O.Ldloc_0),I.Create(O.Ldc_I4,PlusRecipes.MaceKit),I.Create(O.Callvirt,(MethodReference)add.Operand),I.Create(O.Pop));
   var load=type("BrixScriptLoader").Methods.Single(x=>x.Name.EndsWith(".LoadFile"));
   var reads=load.Body.Instructions.Where(x=>x.OpCode==O.Call && ((MethodReference)x.Operand).Name=="ReadAllText").ToArray();
   if(reads.Length!=2)throw new InvalidDataException("Lua loader version");
   foreach(var i in reads)load.Body.GetILProcessor().InsertAfter(i,call("Menu"));
   foreach(var name in new[]{"Get64","Get32"}){
    var icon=method("IconKey",name);var start=icon.Body.Instructions.First();
    string[] keys={"KokiriSword","KokiriShield","KorikiHelmet","KokiriKit","GrenadierKit","SlingerKit"};
    for(int k=0;k<keys.Length;k++){
     var next=I.Create(O.Nop);
     Before(icon,start,I.Create(O.Ldarg_0),I.Create(O.Ldsfld,type("IconKeys").Fields.Single(f=>f.Name==keys[k])),I.Create(O.Bne_Un,next),I.Create(O.Ldc_I4,k),call("Icon"),I.Create(O.Ret),next);
    }
   }
   Func<string,I> field=n=>I.Create(O.Ldfld,type("RecipeDisplay").Fields.Single(f=>f.Name==n));
   End(method("RecipeDisplay","ShowRecipe"),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_0),field("Sword"),I.Create(O.Ldarg_0),field("Shield"),I.Create(O.Ldarg_0),field("Helmet"),call("Preview"));
   var developer=method("Toolbag","lua_EquipTool");
   var invoke=developer.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="EquipTool");
   Before(developer,invoke,I.Create(O.Ldarg_1));
   developer.Body.GetILProcessor().Replace(invoke,call("DevEquip"));
   var write=tool.Methods.Single(x=>x.Name=="OnSerialize");
   var readNet=tool.Methods.Single(x=>x.Name=="OnDeserialize");
   var getBits=(MethodReference)write.Body.Instructions.First(x=>x.Operand is MethodReference && ((MethodReference)x.Operand).Name=="get_syncVarDirtyBits").Operand;
   if(write.Body.Instructions.Count(x=>x.OpCode==O.Ret)!=2 || readNet.Body.Instructions.Count(x=>x.OpCode==O.Ret)!=2 || readNet.Body.Variables[0].VariableType.Name!="Int32")throw new InvalidDataException("Unsupported Tool network layout");
   foreach(var ret in write.Body.Instructions.Where(x=>x.OpCode==O.Ret).ToArray()){
    Before(write,ret,I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),I.Create(O.Ldarg_0),I.Create(O.Call,getBits),call("WriteGear"));
   }
   foreach(var ret in readNet.Body.Instructions.Where(x=>x.OpCode==O.Ret).ToArray()){
    Before(readNet,ret,I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),I.Create(ret==readNet.Body.Instructions.Last()?O.Ldloc_0:O.Ldc_I4_0),call("ReadGear"));
   }
   var spawnGear=type("Toolbag").Methods.Single(x=>x.Name=="SpawnTool" && x.ReturnType.Name=="Tool" && x.Parameters.Count==2);
   var netActive=spawnGear.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_active");
   var getObject=(MethodReference)spawnGear.Body.Instructions.First(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_gameObject").Operand;
   Before(spawnGear,netActive,I.Create(O.Ldarg_2),I.Create(O.Brtrue,netActive),I.Create(O.Ldloc_0),I.Create(O.Callvirt,getObject),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),call("MarkSpawn"));
   var furnace=method("FurnaceOverheadDisplayDriver","OnInventoryChanged");
   Before(furnace,furnace.Body.Instructions.First(),I.Create(O.Ldarg_2),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_3),call("OutputIcon"),I.Create(O.Starg,furnace.Parameters[1]));
   var receive=method("BricktronDamageReceiver","ReceiveAttack");
   Before(receive,receive.Body.Instructions.First(),I.Create(O.Ldarg_3),I.Create(O.Ldarg,receive.Parameters[6]),I.Create(O.Ldarg_0),call("Requested"),I.Create(O.Starg,receive.Parameters[2]));
   var applied=receive.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="ApplyReactionServer");
   Before(receive,applied.Next,I.Create(O.Ldarg_0),I.Create(O.Ldloc_0),I.Create(O.Ldarg,receive.Parameters[6]),call("Knocked"));
   var reaction=receive.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="GetReactionToAttack");
   Before(receive,reaction.Next,I.Create(O.Ldarg_3),I.Create(O.Ldarg,receive.Parameters[6]),call("ResolvePush"));
   End(method("MeleeAttack","GetTargetReaction"),I.Create(O.Ldarg_0),call("PredictPush"));
   var magic=method("Toolbag","EquipMagicalTool");
   var equip=magic.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="EquipTool");
   Before(magic,equip,I.Create(O.Dup),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),call("Carry"));
   var stats=method("Toolbag","CompileToolStatistics");
   var aggregate=stats.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="op_Addition");
   var skip=aggregate.Next.Next;
   var ordinary=stats.Body.Instructions.Single(i=>i.OpCode==O.Brfalse && i.Operand==skip);
   Before(stats,ordinary.Next,I.Create(O.Ldloc_2),call("Costume"),I.Create(O.Brtrue,skip));
   End(method("MeleeWeapon","CreateAttack"),I.Create(O.Dup),call("TuneInPlace"));
   foreach(var change in type("ToolRack").Methods.Where(x=>x.Name.StartsWith("<Start>m__")))
    End(change,I.Create(O.Ldarg_1),call("RackChanged"));
   End(method("RecepteurTracksDisplay","Update"),I.Create(O.Ldarg_0),call("RackChanged"));
   End(method("RecepteurDisplay","UpdateElements"),I.Create(O.Ldarg_0),call("RackChanged"));
   var counts=method("RecepteurOverheadDisplayDriver","OnInventoryChanged");
   var set=counts.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SetOrAddResource");
   Before(counts,set,I.Create(O.Ldarg_0));
   counts.Body.GetILProcessor().Replace(set,call("Counts"));
   var big=method("RecepteurOverheadDisplayDriver","SetBigIcon");
   var storeSprite=big.Body.Instructions.First(x=>x.OpCode==O.Stloc_0);
   Before(big,storeSprite.Next,I.Create(O.Ldloc_0),I.Create(O.Ldarg_0),call("RackBadge"),I.Create(O.Stloc_0));
   var done=I.Create(O.Nop);
   End(counts,I.Create(O.Ldarg_0),call("IsRack"),I.Create(O.Brfalse,done),I.Create(O.Ldarg_0),I.Create(O.Call,big),done);
   var spawn=method("Recipe","SpawnAll");
   var make=spawn.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SpawnUNet");
   Before(spawn,make,I.Create(O.Ldarg_0));
   spawn.Body.GetILProcessor().Replace(make,call("SpawnCraft"));
   var trans=a.GetType("Brix.Transactions.Transactor").Methods.Single(x=>x.Name=="SpawnUNet");
   var before=trans.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_active");
   Before(trans,before,I.Create(O.Ldloc_0),I.Create(O.Ldarg_0),call("BeforeSpawn"));
   End(method("ToolRack","Start"),I.Create(O.Ldarg_0),call("Rack"));
   End(method("Toolbag","OnEquipTool"),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),call("Put"));
   End(method("Toolbag","OnUnequipTool"),I.Create(O.Ldarg_1),call("Take"));
   End(method("ToolRack","GetKit"),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldind_Ref),call("Match"));
   foreach(var asm in a.AssemblyReferences.Where(x=>x.FullName==a.Assembly.Name.FullName).ToArray()){
    foreach(var op in a.GetTypes().SelectMany(t=>t.Methods).Where(x=>x.HasBody).SelectMany(x=>x.Body.Instructions)){
     var target=op.Operand as MethodReference;
     if(target==null || target.DeclaringType.FullName!="MaceKit")continue;
     target.ReturnType=Local(a,asm,target.ReturnType);
     foreach(var p in target.Parameters)p.ParameterType=Local(a,asm,p.ParameterType);
    }
    a.AssemblyReferences.Remove(asm);
   }
 }
}
