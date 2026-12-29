using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class Sections {
    static readonly Regex Match=new Regex("^(Update|LateUpdate|FixedUpdate|OnGUI|UNetStaticUpdate|UpdateClients|InternalUpdate|UpdateServerObjects|UNetUpdate|OnSerialize|CheckProjectForWork|GetInstruction|SendProjectInstruction|lua_GetFightersInfo|lua_GetIdlersInfo|lua_GetBuildersInfo|ProcessCurrentWorkSequence|RunBehavior|RunBehaviour|RefreshAll|FindPath|EvaluatePath|TryGetPath|PackageFor|ProcessPacket|ReadMessage|HandleReader|Filter|FindBest|GetCases|GetBranches|GetPath|BuildPath|UpdateVision|ProcessFrame|RefreshVision|UpdateFog|RefreshCrew|UpdateScene|UpdateAll|UpdateAllClients)$");
    public static void Main(string[] args) {
        string dir=args[0];
        using(var probe=ModuleDefinition.ReadModule(Path.Combine(dir,"MatchProbe.dll")))
        using(var output=new StreamWriter(Path.Combine(dir,"..","..","sections.txt"))){
            var wide=typeof(OpCodes).GetFields().Select(f=>(OpCode)f.GetValue(null)).ToDictionary(x=>x.Name);
            int n=0;
            foreach(var name in new[]{"Assembly-CSharp-firstpass","CastleStoryPlus","UnityEngine.Networking"}){
                string path=Path.Combine(dir,name+".dll");
                using(var resolver=new DefaultAssemblyResolver()){
                    resolver.AddSearchDirectory(dir);
                    using(var module=ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)),new ReaderParameters{AssemblyResolver=resolver})){
                        var enter=module.ImportReference(probe.GetType("FrameSections").Methods.Single(m=>m.Name=="Enter"));
                        var exit=module.ImportReference(probe.GetType("FrameSections").Methods.Single(m=>m.Name=="Exit"));
                        foreach(var t in module.GetTypes())
                        foreach(var m in t.Methods.Where(m=>m.HasBody && (Match.IsMatch(m.Name) || m.Name=="Tick" && !t.FullName.StartsWith("Motus.") || m.Name=="MoveNext" && t.FullName.Contains("Loop")))){
                            if(n>=2048)throw new InvalidOperationException();
                            output.WriteLine(t.FullName+"::"+m.Name);
                            var body=m.Body;
                            var local=new VariableDefinition(enter.ReturnType);
                            body.Variables.Add(local);
                            var il=body.GetILProcessor();
                            var first=body.Instructions[0];
                            foreach(var i in body.Instructions.ToArray()){
                                if(i.OpCode.OperandType==OperandType.ShortInlineBrTarget)i.OpCode=wide[i.OpCode.Name.Substring(0,i.OpCode.Name.Length-2)];
                                if(i.OpCode!=OpCodes.Ret)continue;
                                i.OpCode=OpCodes.Ldloc;
                                i.Operand=local;
                                var id=il.Create(OpCodes.Ldc_I4,n);
                                var call=il.Create(OpCodes.Call,exit);
                                il.InsertAfter(i,id);
                                il.InsertAfter(id,call);
                                il.InsertAfter(call,il.Create(OpCodes.Ret));
                            }
                            il.InsertBefore(first,il.Create(OpCodes.Call,enter));
                            il.InsertBefore(first,il.Create(OpCodes.Stloc,local));
                            n++;
                        }
                        module.Write(path);
                    }
                }
            }
            Console.WriteLine(n+" sections");
        }
    }
}
