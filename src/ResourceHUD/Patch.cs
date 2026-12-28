using System;
using System.IO;
using System.Linq;

using Mono.Cecil;
using Mono.Cecil.Cil;
internal static class HudPatch {
 public static void Apply(ModuleDefinition a,ModuleDefinition h){
   var hud=h.GetType("ResourceHUD");
   var gate=a.ImportReference(hud.Methods.Single(x=>x.Name=="SetPlaying"));
   var storage=a.GetType("FactionStorage");
   var init=storage.Methods.Single(x=>x.Name=="Init");
   var il=init.Body.GetILProcessor();
   var end=init.Body.Instructions.Last();
   if(end.OpCode!=OpCodes.Ret)throw new InvalidDataException("FactionStorage.Init");
   end.OpCode=OpCodes.Ldarg_0;
   il.Emit(OpCodes.Ldarg_0);
   il.Emit(OpCodes.Ldfld,storage.Fields.Single(x=>x.Name=="storage"));
   il.Emit(OpCodes.Call,a.ImportReference(hud.Methods.Single(x=>x.Name=="Attach")));
   il.Emit(OpCodes.Ret);
   var driver=a.GetType("Brix.NewUI.LoadingScreen.LoadingScreenDriver");
   var start=driver.Methods.Single(x=>x.Name=="OnLoadGame");
   il=start.Body.GetILProcessor();
   var first=start.Body.Instructions.First();
   il.InsertBefore(first,il.Create(OpCodes.Ldc_I4_0));
   il.InsertBefore(first,il.Create(OpCodes.Call,gate));
   var finish=driver.Methods.Single(x=>x.Name=="OnAnimationEndGameBegins");
   il=finish.Body.GetILProcessor();end=finish.Body.Instructions.Last();
   if(end.OpCode!=OpCodes.Ret)throw new InvalidDataException("Loading screen");
   end.OpCode=OpCodes.Ldc_I4_1;
   il.Emit(OpCodes.Call,gate);il.Emit(OpCodes.Ret);
 }
}
