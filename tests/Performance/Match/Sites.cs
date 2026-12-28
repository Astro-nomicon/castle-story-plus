// Lab only. Run after attaching MatchProbe to the disposable copies.
using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class Sites {
    static string Kind(Instruction i) {
        if(i.OpCode==OpCodes.Newarr) return "array\t"+i.Operand;
        if(i.OpCode==OpCodes.Box) {
            var t=(TypeReference)i.Operand;
            if(t.IsValueType && !t.FullName.StartsWith("System.Nullable"))return "box\t"+t;
        }
        var m=i.Operand as MethodReference;
        if(m==null) return null;
        if(i.OpCode==OpCodes.Newobj && !m.DeclaringType.IsValueType) return "new\t"+m.DeclaringType;
        if(i.OpCode==OpCodes.Call || i.OpCode==OpCodes.Callvirt) {
            if(m.ReturnType.IsArray || m.ReturnType.FullName=="System.String" ||
               m.DeclaringType.FullName=="System.Linq.Enumerable" ||
               (m.Name=="GetEnumerator" && !m.ReturnType.IsValueType))
                return "call\t"+m.DeclaringType+"::"+m.Name;
        }
        return null;
    }

    public static void Main(string[] args) {
        bool inventory=args.Length>1 && args[1]=="inventory";
        string dir=Path.GetFullPath(args[0]);
        var lab=Directory.GetParent(dir).Parent.Parent;
        if(File.ReadAllText(Path.Combine(lab.FullName,"match.lab")).Trim()!="Plus offline benchmark")
            throw new Exception("Test copies only");
        int id=0;
        var wide=typeof(OpCodes).GetFields().Where(x=>x.FieldType==typeof(OpCode))
            .Select(f=>(OpCode)f.GetValue(null)).ToDictionary(x=>x.Name);
        using(var file=new StreamWriter(Path.Combine(Directory.GetParent(dir).Parent.FullName,"sites.tsv")))
        using(var probe=ModuleDefinition.ReadModule(Path.Combine(dir,"MatchProbe.dll"))) {
            var targets=new[]{"Assembly-CSharp-firstpass","CastleStoryPlus","UnityEngine.Networking"};
            if(inventory)targets=targets.Concat(new[]{"Brix.Core"}).ToArray();
            foreach(var name in targets) {
                var path=Path.Combine(dir,name+".dll");
                using(var resolver=new DefaultAssemblyResolver()) {
                    resolver.AddSearchDirectory(dir);
                    var options=new ReaderParameters { AssemblyResolver=resolver };
                    using(var module=ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)),options)) {
                        var hit=module.ImportReference(probe.GetType("MatchMemory").Methods.Single(m=>m.Name=="Hit"));
                        var array=module.ImportReference(probe.GetType("MatchMemory").Methods.Single(m=>m.Name=="ArrayHit"));
                        foreach(var type in module.GetTypes())
                        foreach(var method in type.Methods.Where(m=>m.HasBody)) {
                            var il=method.Body.GetILProcessor();
                            int before=id;
                            foreach(var ins in method.Body.Instructions.ToArray()) {
                                var kind=Kind(ins);
                                if(kind==null)continue;
                                if(inventory && (kind.StartsWith("call") || kind.StartsWith("box")))continue;
                                if(id>=65536)throw new Exception("Probe capacity");
                                file.WriteLine(id+"\t"+name+"\t"+type.FullName+"::"+method.Name+"\t"+ins.Offset+"\t"+kind);
                                if(inventory && (ins.OpCode==OpCodes.Newarr || ((MethodReference)ins.Operand).DeclaringType.IsArray)){
                                    var elem=ins.OpCode==OpCodes.Newarr ? (TypeReference)ins.Operand :
                                        ((ArrayType)((MethodReference)ins.Operand).DeclaringType).ElementType;
                                    il.InsertAfter(ins,il.Create(OpCodes.Call,array));
                                    il.InsertAfter(ins,il.Create(OpCodes.Ldc_I4,id));
                                    il.InsertAfter(ins,il.Create(OpCodes.Sizeof,elem));
                                    il.InsertAfter(ins,il.Create(OpCodes.Dup));
                                } else if(ins.OpCode==OpCodes.Newarr) {
                                    il.InsertAfter(ins,il.Create(OpCodes.Call,array));
                                    il.InsertAfter(ins,il.Create(OpCodes.Ldc_I4,id));
                                    il.InsertAfter(ins,il.Create(OpCodes.Conv_I4));
                                    il.InsertAfter(ins,il.Create(OpCodes.Ldlen));
                                    il.InsertAfter(ins,il.Create(OpCodes.Dup));
                                } else {
                                    il.InsertAfter(ins,il.Create(OpCodes.Call,hit));
                                    il.InsertAfter(ins,il.Create(OpCodes.Ldc_I4,id));
                                }
                                id++;
                            }
                            if(before!=id)foreach(var ins in method.Body.Instructions)
                                if(ins.OpCode.OperandType==OperandType.ShortInlineBrTarget)
                                    ins.OpCode=wide[ins.OpCode.Name.Substring(0,ins.OpCode.Name.Length-2)];
                        }
                        module.Write(path);
                    }
                }
            }
        }
        Console.WriteLine(id+" sites");
    }
}
