using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Called by the manager only on a private working copy.
public static class CspPatch {
    public static void Build(string dir,string managed){
        using(var resolver=new DefaultAssemblyResolver()){
            resolver.AddSearchDirectory(managed);
            var opts=new ReaderParameters{AssemblyResolver=resolver};
            using(var src=ModuleDefinition.ReadModule(Path.Combine(dir,"CastleStoryPlus.dll"),opts))
            foreach(string name in new[]{"Assembly-CSharp-firstpass.dll","UnityEngine.Networking.dll"}){
                string file=Path.Combine(dir,name);
                using(var game=ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(file)),opts)){
                    Func<string,MethodReference> hook=key=>{
                        string[] parts=key.Split('.');
                        var type=src.GetType(parts.Length==1?"StoryProbe":parts[0]);
                        return game.ImportReference(type.Methods.Single(x=>x.Name==parts.Last()));
                    };
                    if(name=="Assembly-CSharp-firstpass.dll")Gameplay(game,hook);
                    else Network(game,hook);
                    game.Write(file);
                }
            }
        }
    }
    static void Gameplay(ModuleDefinition game,Func<string,MethodReference> hook){
        Func<string,string,MethodDefinition> method=(t,n)=>game.GetType(t).Methods.Single(x=>x.Name==n);
        int replaced=0;
        foreach(var fn in new[]{method("Brix.Legacy.LookAt","Refresh"),method("Brix.Legacy.Facing","Face"),method("Brix.Legacy.Vidangeur","FixedUpdate")}) {
            foreach(var i in fn.Body.Instructions) {
                if(i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).FullName=="UnityEngine.Camera UnityEngine.Camera::get_main()") {
                    i.Operand=hook("MainCamera"); replaced++;
                }
            }
        }
        if(replaced!=11) throw new InvalidDataException("Camera");
        Action<MethodDefinition,string> prefix=(fn,name)=>fn.Body.GetILProcessor().InsertBefore(fn.Body.Instructions[0],Instruction.Create(OpCodes.Call,hook(name)));
        prefix(method("Brix.Input.CameraScript","Update"),"UnitBars.Tick");
        prefix(method("Brix.Legacy.Vidangeur","Update"),"UnitBars.Tick");
        prefix(method("GA_Queue","SubmitError"),"Failed");
        var loop=method("GA_Queue/<SubmitQueue>c__Iterator0","MoveNext");
        var pause=loop.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="SubmitInterval");
        loop.Body.GetILProcessor().InsertAfter(pause,Instruction.Create(OpCodes.Call,hook("Interval")));
        Action<MethodDefinition,int,string,string> buffer=(fn,offset,kind,name)=>{
            var i=fn.Body.Instructions.Single(ins=>ins.Offset==offset);
            if(i.OpCode!=OpCodes.Newarr || ((TypeReference)i.Operand).FullName!=kind)
                throw new InvalidDataException(fn.Name);
            i.OpCode=OpCodes.Call;
            i.Operand=hook(name);
        };
        buffer(method("BlurEffect","DownSample4x"),15,"UnityEngine.Vector2","Taps");
        buffer(method("BlurEffect","FourTapCone"),25,"UnityEngine.Vector2","Taps");
        buffer(method("GlowEffect","FourTapCone"),25,"UnityEngine.Vector2","Taps");
        var bridge=method("Brix.Game.Components.MagicBridge","UpdateMesh");
        buffer(bridge,0x5f,"UnityEngine.Vector3","Vertices");
        buffer(bridge,0x68,"System.Int32","Indices");
        buffer(bridge,0x1d7,"UnityEngine.Vector3","Normals");
        var ray=method("Brix.NewUI.Tooltips.TooltipPositioner","RayCastPoint");
        if(ray.IsStatic || ray.Parameters.Count!=3 || ray.Body.ExceptionHandlers.Count!=0)
            throw new InvalidDataException("Ray");
        ray.Body=new MethodBody(ray);
        var il=ray.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call,hook("Ray"));
        il.Emit(OpCodes.Ret);
        var anim=method("Brix.Game.Components.AnimatedProgression","Update");
        foreach(var i in anim.Body.Instructions.Where(ins=>ins.Offset>=0x9c && ins.Offset<0xcb)) {
            if(i.Offset==0x9c) {
                i.OpCode=OpCodes.Call;
                i.Operand=hook("PlayEffects");
            } else { i.OpCode=OpCodes.Nop; i.Operand=null; }
        }

        CacheOffsets(method("Brix.Game.AI.FloorPicker","GetNearestFreePosition"));
        var start=method("Brix.Game.AI.Damage.BricktronDamageReceiver","Start");
        var first=start.Body.Instructions[0];
        var reg=start.Body.GetILProcessor();
        reg.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_0));
        reg.InsertBefore(first,Instruction.Create(OpCodes.Call,hook("UnitBars.Register")));
        const string menu="Brix.UI.Builder.Menu.LegacyGeneralOptionsMenu";
        prefix(method(menu,"OnEnable"),"PlusSettings.Enter");
        prefix(method(menu,"OnDisable"),"PlusSettings.Leave");
        foreach(string t in new[]{"Brix.UI.MainMenu.MainMenuMusic","Brix.Game.GameClock","Brix.Legacy.Vidangeur"})
            prefix(method(t,"Update"),"PlusSettings.Hotkey");

        var box=method("Brix.Input.BoxDragPicker","TryHoverEndBoxDrag");
        var picker=box.Body.GetILProcessor();
        first=box.Body.Instructions[0];
        picker.InsertBefore(first,Instruction.Create(OpCodes.Ldarg_1));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Call,(MethodReference)box.Body.Instructions.Single(i=>i.Offset==8).Operand));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Brtrue,first));
        picker.InsertBefore(first,Instruction.Create(OpCodes.Ret));
        var icon=method("Brix.Game.AI.Labor","GetAssignationIcon");
        var icons=icon.Body.GetILProcessor();
        foreach(var call in icon.Body.Instructions.Where(i=>i.OpCode==OpCodes.Callvirt).ToArray()){
            icons.InsertBefore(call,Instruction.Create(OpCodes.Dup));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Brtrue,call));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Pop));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Ldnull));
            icons.InsertBefore(call,Instruction.Create(OpCodes.Ret));
        }
    }
    static void Network(ModuleDefinition game,Func<string,MethodReference> hook){
        int total=0;
        foreach(string side in new[]{"NetworkClient","NetworkServerSimple"}) {
            var type=game.GetType("UnityEngine.Networking."+side);
            foreach(var fn in type.Methods.Where(m=>m.HasBody && (m.Name=="Configure" || m.Name==(side=="NetworkClient"?"PrepareForConnect":"Initialize")))) {
                var il=fn.Body.GetILProcessor();
                foreach(var call in fn.Body.Instructions.Where(i=>i.OpCode==OpCodes.Newobj &&
                    ((MethodReference)i.Operand).DeclaringType.FullName=="UnityEngine.Networking.HostTopology").ToArray()) {
                    var limit=call.Previous;
                    if(limit.OpCode!=OpCodes.Ldarg_2 && limit.OpCode!=OpCodes.Ldc_I4_8) throw new InvalidDataException();
                    // Leave the original configuration on the stack for HostTopology.
                    il.InsertBefore(limit,Instruction.Create(OpCodes.Dup));
                    il.InsertBefore(limit,Instruction.Create(OpCodes.Call,hook("PlusSettings.Network")));
                    total++;
                }
            }
        }
        if(total!=4) throw new InvalidDataException("Состав сетевой библиотеки отличается.");
    }
    static void CacheOffsets(MethodDefinition fn) {
        var type=fn.DeclaringType;
        var list=fn.Body.Instructions;
        var init=list.TakeWhile(i=>i.Offset<0xdc).ToArray();
        if(init[1].OpCode!=OpCodes.Newarr || init.Count(i=>i.OpCode==OpCodes.Stobj)!=9 ||
           list[init.Length].OpCode!=OpCodes.Stloc_0 || type.Methods.Any(m=>m.Name==".cctor"))
            throw new InvalidOperationException("FloorPicker");
        var data=new FieldDefinition("StoryFixOffsets",FieldAttributes.Private | FieldAttributes.Static |
            FieldAttributes.InitOnly,fn.Body.Variables[0].VariableType);
        type.Fields.Add(data);
        var ctor=new MethodDefinition(".cctor",MethodAttributes.Private | MethodAttributes.Static |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,fn.Module.TypeSystem.Void);
        type.Methods.Add(ctor);
        var il=ctor.Body.GetILProcessor();
        foreach(var i in init) { list.RemoveAt(0);il.Append(i); }
        il.Emit(OpCodes.Stsfld,data);il.Emit(OpCodes.Ret);
        list.Insert(0,Instruction.Create(OpCodes.Ldsfld,data));
    }
}

