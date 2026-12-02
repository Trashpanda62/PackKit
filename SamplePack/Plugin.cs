using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using PackKit;
using UnityEngine;

namespace SamplePack
{
    /// A tiny third-party style pack: 2 balls (one fusion, one evolution-only with a soft cross-pack row), 2 passives and 1 pair bonus.
    /// Copy this folder, change the namespace strings below and the content, and you have your own pack.
    [BepInPlugin("sample.pack", "Sample Pack", "1.0.0")]
    public class Plugin : BasePlugin
    {
        const string Ns = "sample.pack";

        public override void Load()
        {
            // 1. Say who you are (namespace for all your keys, display name, version, lowest PackKit API you need).
            Core.Begin(this, Ns, "Sample Pack", "1.0.0", minApi: 1);

            // 2. Describe your content. Keys are permanent: never rename a key after release.
            Core.Add(new BallDef
            {
                Key = "sparkball", Name = "Spark Ball", CloneFrom = (int)HeroType.kLightning, DmgType = DamageType.kLightning,
                Color = new Color(1f, 0.9f, 0.3f), HitEffects = new StatusEffectType[0], BonusMin = 42, BonusMax = 80,
                Lvl = new[] { "A sample fusion ball. Hits hard and does nothing else.", "+2 damage.", "+3 damage." },
                KeyRecipes = new[]
                {
                    new[] { "vanilla.ball.charm", "vanilla.ball.stone" },
                    new[] { "vanilla.ball.cell", "vanilla.ball.light" },
                },
            });
            Core.Add(new BallDef
            {
                Key = "sparkstorm", Name = "Spark Storm", CloneFrom = (int)HeroType.kLightning, DmgType = DamageType.kLightning,
                Color = new Color(1f, 0.6f, 0.1f), HitEffects = new StatusEffectType[0], BonusMin = 48, BonusMax = 92, EvolutionOnly = true,
                Lvl = new[] { "A sample evolution. Made from the Spark Ball.", "+2 damage.", "+3 damage." },
                KeyRecipes = new[]
                {
                    new[] { "sample.pack.ball.sparkball", "vanilla.ball.wind" },                    // own ball plus vanilla
                    new[] { "sample.pack.ball.sparkball", "bxp.expansionpack.ball.echo" },          // soft row: dropped when Expansion Pack is not loaded
                    new[] { "bxp.highroller.ball.jackpot", "sample.pack.ball.sparkball" },          // soft row on a pack that may not exist
                },
            });
            Core.Add(new PassiveDef
            {
                Key = "charm", Name = "Sample Charm", CloneFrom = 24,
                Lvl = new[] { "Critical chance +3%.", "Critical chance +5%.", "Critical chance +7%." },
                Apply = (u, l) => u.CritChance += new[] { .03f, .05f, .07f }[l],
            });
            Core.Add(new PassiveDef
            {
                Key = "boots", Name = "Sample Boots", CloneFrom = 11,
                Lvl = new[] { "Fire rate +4%.", "Fire rate +6%.", "Fire rate +8%." },
                Apply = (u, l) => u.FireRate *= new[] { 1.04f, 1.06f, 1.08f }[l],
            });
            // A pair bonus: hold both passives (a vanilla one counts too) and get an extra effect scaling with the lower level.
            Core.Add(new PairDef
            {
                Name = "Sample Pair", A = "sample.pack.passive.charm", B = "vanilla.passive.magnet",
                Apply = (u, step) => u.PickupRange += new[] { .2f, .3f, .4f }[step],
            });

            // 3. Your own gameplay patches go in your own Harmony instance (optional). Shared systems belong to PackKit.
            ClassInjector.RegisterTypeInIl2Cpp<Runner>();
            AddComponent<Runner>();

            // 4. Hand everything over. After this call PackKit owns registration, ids, saves and level-up cards.
            Core.End();
            Log.LogInfo("Sample Pack loaded.");
        }
    }

    /// Each pack DLL needs its own uniquely named MonoBehaviour that calls Core.Tick().
    public class Runner : MonoBehaviour
    {
        public Runner(IntPtr p) : base(p) { }
        void Update() { Core.Tick(); }
    }
}
