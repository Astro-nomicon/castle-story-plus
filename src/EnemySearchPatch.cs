using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class EnemySearchPatch
{
    internal static void Apply(ModuleDefinition game,ModuleDefinition src)
    {
        var type=src.GetType("EnemySearch");
        var method=game.GetType("LaborInstinct").Methods.Single(m=>
            m.Name=="FightableEnemy" && m.Parameters.Count==3);
        var body=method.Body;
        var loop=body.ExceptionHandlers.Single();
        var calls=body.Instructions.Where(i=>i.Operand is MethodReference).ToArray();
        var begin=calls.Single(i=>((MethodReference)i.Operand).Name=="GetClosestEnemies");
        var read=calls.Single(i=>((MethodReference)i.Operand).Name=="get_Current");
        var next=calls.Single(i=>((MethodReference)i.Operand).Name=="MoveNext");
        var dispose=calls.Single(i=>((MethodReference)i.Operand).Name=="Dispose");
        var layers=game.GetType("Brix.Game.AI.Labor").Methods.Single(m=>m.Name=="GetClosestEnemies").Body;
        if(layers.CodeSize!=0x2c || layers.Instructions[3].OpCode!=OpCodes.Ldc_I4_2 ||
           layers.Instructions[5].OpCode!=OpCodes.Ldc_I4_1 || (sbyte)layers.Instructions[8].Operand!=37 ||
           begin.Offset!=0x1b || begin.Next.OpCode!=OpCodes.Stloc_0 || body.Variables.Count!=4 ||
           loop.HandlerType!=ExceptionHandlerType.Finally || loop.TryStart.Offset!=0x30 ||
           read.Offset!=0x36 || next.Offset!=0x61 || dispose.Offset!=0x77 ||
           loop.HandlerEnd.Offset!=0x7d || body.CodeSize!=0xd7)
            throw new InvalidDataException("Enemy search version");

        // Replace just the ordered enumeration. Leave the game's combat
        // priorities, early exit, finally block and last-attacker fallback intact.
        var il=body.GetILProcessor();
        begin.OpCode=OpCodes.Call;
        begin.Operand=game.ImportReference(type.Methods.Single(m=>m.Name=="Begin"));
        var store=begin.Next;
        while(store.Next!=loop.TryStart)il.Remove(store.Next);
        body.Variables[0].VariableType=game.ImportReference(type);
        body.Variables.RemoveAt(3);
        body.Variables.RemoveAt(2);
        foreach(var i in body.Instructions)
            if(i.OpCode==OpCodes.Ldloc_2)i.OpCode=OpCodes.Ldloc_0;
        read.Operand=game.ImportReference(type.Methods.Single(m=>m.Name=="get_Current"));
        next.Operand=game.ImportReference(type.Methods.Single(m=>m.Name=="MoveNext"));
    }
}
