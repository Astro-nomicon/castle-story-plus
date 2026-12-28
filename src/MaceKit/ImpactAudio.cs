using System;
using UnityEngine;
using Brix.Game.AI.Damage;

public static class ImpactAudio
{
    const int Rate = 24000;
    const int Voices = 6;
    static readonly AudioClip[] clips = new AudioClip[6];
    static readonly AudioSource[] playing = new AudioSource[Voices];
    static int next, variation;

    // Keep footsteps, misses, attack orders, grunts and other professions intact.
    public static void AnimationSound(string sound, GameObject actor)
    {
        switch (sound)
        {
            case "Knight_Attack_Hit":
            case "Knight_Attack_Kill":
            case "Knight_Attack_Blocked":
            case "Knight_Attack_SwordHit_Front":
            case "Knight_Attack_SwordHit_Left":
            case "Knight_Attack_SwordHit_Right":
                if (MaceKit.HasMace(actor)) return;
                break;
        }
        Brix.Audio.SoundEngine.Play(sound, actor);
    }

    // Use the same replicated reaction that drives the victim's hurt sound.
    // Playing from ReceiveAttack as well would double every hit on the host.
    public static void Reaction(int value, Vector3 contact, GameObject attacker)
    {
        var reaction = (DamageReaction)value;
        if (reaction == DamageReaction.Failed || reaction == DamageReaction.Ignored ||
            !MaceKit.HasMace(attacker) || BoltSound.Level(contact, StoryProbe.MainCamera(), true) <= 0f) return;

        int group = reaction == DamageReaction.Block ? 2 :
            reaction == DamageReaction.Smash || reaction == DamageReaction.Die ||
            reaction == DamageReaction.ForceOverkill ? 1 : 0;
        int index = group * 2 + (variation++ & 1);
        if (!clips[index])
        {
            var data = Synthesize(index);
            var clip = AudioClip.Create("Mace impact " + index, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            clips[index] = clip;
        }

        // Bound simultaneous impacts in a crowd. BoltSound follows the game
        // SFX/master sliders, camera attenuation, focus and mute even mid-clip.
        if (playing[next]) playing[next].Stop();
        var emitter = new GameObject("Mace impact");
        emitter.transform.position = contact;
        var source = playing[next] = emitter.AddComponent<AudioSource>();
        next = (next + 1) % Voices;
        source.clip = clips[index];
        source.spatialBlend = 0f;
        source.panStereo = 0f;
        source.dopplerLevel = 0f;
        emitter.AddComponent<BoltSound>().Play(source, true);
    }

    // A short descending thud, a hard initial crack and damped iron resonances.
    // Use a local noise generator so sound never advances the game's combat RNG.
    static float[] Synthesize(int index)
    {
        var samples = new float[Rate / 2];
        var noise = new System.Random(812 + index);
        bool smash = index / 2 == 1, block = index / 2 == 2;
        double pitch = ((index & 1) == 0 ? 1 : .916) * (smash ? .86 : block ? 1.22 : 1);
        double low = 0, mid = 0, peak = .001;
        for (int i = 0; i < samples.Length; i++)
        {
            double t = (double)i / Rate, a = 2 * Math.PI * pitch * t;
            double n = noise.NextDouble() * 2 - 1;
            low += .105 * (n - low);
            mid += .58 * (n - mid);
            double body = Math.Sin(88 * a + 9 * (1 - Math.Exp(-75 * t))) * Math.Exp(-(smash ? 14 : 22) * t);
            body += .49 * Math.Sin(179 * a + 4 * (1 - Math.Exp(-90 * t))) * Math.Exp(-30 * t);
            body += 1.5 * low * Math.Exp(-24 * t);
            double crack = (n - mid) * 1.9 * Math.Exp(-186 * t) + mid * 1.3 * Math.Exp(-62 * t);
            double iron = Math.Sin(648 * a) * .38 + Math.Sin(1173 * a) * .22 +
                          Math.Sin(2037 * a) * .14 + Math.Sin(3579 * a) * .08;
            double value = (block ? .28 : 1) * body + crack +
                           (block ? 1.2 : .47) * iron * Math.Exp(-(block ? 15 : 28) * t);
            value *= Math.Min(1, t * 2800) * Math.Min(1, (.5 - t) * 50);
            peak = Math.Max(peak, Math.Abs(value));
            samples[i] = (float)value;
        }
        float gain = (float)((smash ? .98 : block ? .76 : .88) / peak);
        for (int i = 0; i < samples.Length; i++) samples[i] *= gain;
        return samples;
    }
}
