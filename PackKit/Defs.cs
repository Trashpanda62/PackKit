#pragma warning disable CS0649
using System;
using UnityEngine;

namespace PackKit
{
    /// Plain data classes. A pack fills them in; the host copies them by field name (Bag), so every DLL carries its own copy of this file.
    internal class PassiveDef
    {
        public int Type;
        public string Pack, Key, Name;
        public string[] Lvl;
        public int CloneFrom;
        public Action<UpgradeMgr, int> Apply;
        public bool Filler;
        public bool Late;               // curse or boss grade: offered only after 3 other passives
        public object Asm;              // System.Reflection.Assembly that holds Art\<key>.png
    }

    internal class BallDef
    {
        public int Type;
        public string Pack, Key, Name;
        public int CloneFrom;
        public DamageType DmgType;
        public Color Color;
        public StatusEffectType[] HitEffects;
        public string[] Lvl;
        public HeroType[][] CandidateRecipes;   // vanilla-only candidates for fusion balls (2 are picked per game)
        public bool EvolutionOnly;
        public int BonusMin, BonusMax;
        public int DmgMult;
        public int[] Poison;                    // min, max, stacks
        public int[] Burn;                      // min, max, stacks, length
        public HeroType[][] Recipes;            // hard rows (evolution-only balls)
        public string[][] KeyRecipes;           // soft rows by full key; a row with an unknown part is dropped
        public Action<Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int>, HeroInfo> Configure;   // extra property edits (gets the clone source)
        public Action<UpgradeTier, int> TierStep;                                                          // extra per-tier steps
        public bool Filler;
        public object Asm;
    }

    internal class BuildingDef
    {
        public int Type;
        public string Pack, Key, Name, Desc;
        public int CloneFrom;
        public int[] BonusByLvl;
        public Color Color;
        public string Kind;                     // "rerolls", "firerate", "gold", "xp"
        public bool Filler;
        public object Asm;
    }

    internal class CharDef
    {
        public int Type;
        public string Pack, Key, Name, Flavor, Gameplay;
        public string StarterBallKey;           // full key of the starter ball (a vanilla ball: vanilla.ball.<name>)
        public float DmgMult = 1f, ReloadMult = 1f, FireRateMult = 1f;
        public Color Color;
        public bool Filler;
        public object Asm;
    }

    internal class PairDef
    {
        public string Name, A, B;               // passive full keys (vanilla.passive.<name> for vanilla)
        public Action<UpgradeMgr, int> Apply;   // step 0..2 = lower of the two levels
    }
}
