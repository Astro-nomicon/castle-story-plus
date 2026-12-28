using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ImpactPatch
{
    public static void Apply(ModuleDefinition game, ModuleDefinition src)
    {
        var audio = src.GetType("ImpactAudio");
        var animation = game.ImportReference(audio.Methods.Single(m => m.Name == "AnimationSound"));
        var reaction = game.ImportReference(audio.Methods.Single(m => m.Name == "Reaction"));
        var unit = game.GetType("Brix.Game.AI.Damage.BricktronDamageReceiver");
        var structure = game.GetType("Brix.Game.AI.Damage.ObjectDamageReceiver");
        var movement = game.GetType("Brix.Game.AI.Locomotion4");

        foreach (var method in new[] {
            movement.Methods.Single(m => m.Name == "HandleEvent"),
            unit.Methods.Single(m => m.Name == "_Kill")
        })
        {
            var play = method.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                ((MethodReference)i.Operand).FullName ==
                "System.Void Brix.Audio.SoundEngine::Play(System.String,UnityEngine.GameObject)");
            play.Operand = animation;
        }

        foreach (var receiver in new[] { unit, structure })
        {
            var method = receiver.Methods.Single(m => m.Name == "OnEventClientDamageReaction");
            if (method.IsStatic || method.Parameters.Count != 5 ||
                method.Parameters[0].ParameterType.Name != "DamageReaction" ||
                method.Parameters[1].ParameterType.FullName != "UnityEngine.Vector3" ||
                method.Parameters[4].ParameterType.FullName != "UnityEngine.GameObject")
                throw new InvalidDataException(method.FullName);
            var il = method.Body.GetILProcessor();
            var first = method.Body.Instructions.First();
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_2));
            il.InsertBefore(first, il.Create(OpCodes.Ldarg, method.Parameters[4]));
            il.InsertBefore(first, il.Create(OpCodes.Call, reaction));
        }
    }
}
