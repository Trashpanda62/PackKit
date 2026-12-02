using System;
using System.Collections.Generic;

namespace PackKit
{
    /// The merged tables of every loaded pack. Index = id - base. Reserved ids whose key is not loaded hold filler entries.
    internal static class Content
    {
        internal static int HeroBase { get { return KeyMap.Bases[0]; } }
        internal static int PassiveBase { get { return KeyMap.Bases[1]; } }
        internal static int CharBase { get { return KeyMap.Bases[2]; } }
        internal static int BuildingBase { get { return KeyMap.Bases[3]; } }

        internal static BallDef[] Balls = new BallDef[0];
        internal static PassiveDef[] Passives = new PassiveDef[0];
        internal static CharDef[] Chars = new CharDef[0];
        internal static BuildingDef[] Buildings = new BuildingDef[0];
        internal static readonly List<PairDef> Pairs = new List<PairDef>();
        internal static readonly List<Action<UpgradeMgr>> CalcHandlers = new List<Action<UpgradeMgr>>();
        internal static readonly List<Action> ResetHandlers = new List<Action>();
        /// Sum of the level bonuses of built buildings with Kind "custom", by building id. Reset on every town recalculation.
        internal static readonly Dictionary<int, int> BuildingTotals = new Dictionary<int, int>();
        internal static readonly HashSet<string> ActivePacks = new HashSet<string>();

        internal static BallDef BallOf(int type) { int i = type - HeroBase; return i >= 0 && i < Balls.Length ? Balls[i] : null; }
        internal static PassiveDef PassiveOf(int type) { int i = type - PassiveBase; return i >= 0 && i < Passives.Length ? Passives[i] : null; }
        internal static CharDef CharOf(int type) { int i = type - CharBase; return i >= 0 && i < Chars.Length ? Chars[i] : null; }
        internal static BuildingDef BuildingOf(int type) { int i = type - BuildingBase; return i >= 0 && i < Buildings.Length ? Buildings[i] : null; }

        internal static bool IsEvolutionOnly(int type) { var d = BallOf(type); return d != null && d.EvolutionOnly; }
        internal static bool IsNewHero(int type) { return type >= HeroBase; }
        internal static bool IsNewPassive(int type) { return type >= PassiveBase; }
        internal static bool IsNewChar(int type) { return type >= CharBase; }
        internal static bool IsNewBuilding(int type) { return type >= BuildingBase; }

        /// Resolves a part key to a ball type: "vanilla.ball.<name>" or a registered pack ball key. -1 if unknown.
        internal static int ResolveBall(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            if (key.StartsWith("vanilla.ball.", StringComparison.Ordinal)) return VanillaId(typeof(HeroType), key.Substring(13), HeroBase);
            int id = KeyMap.Get("ball", key);
            if (id < 0) return -1;
            var d = BallOf(id);
            return d != null && !d.Filler ? id : -1;
        }

        internal static int ResolvePassive(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            if (key.StartsWith("vanilla.passive.", StringComparison.Ordinal)) return VanillaId(typeof(PassiveType), key.Substring(16), PassiveBase);
            int id = KeyMap.Get("passive", key);
            if (id < 0) return -1;
            var d = PassiveOf(id);
            return d != null && !d.Filler ? id : -1;
        }

        /// Passive part of a pair: any registered key or vanilla.passive.<name>; vanilla passives share the id space below the base.
        internal static int ResolvePassiveAny(string key) { return ResolvePassive(key); }

        static int VanillaId(Type enumType, string name, int limit)
        {
            foreach (var n in Enum.GetNames(enumType))
            {
                if (n.Length < 2 || n[0] != 'k') continue;
                if (string.Equals(n.Substring(1), name, StringComparison.OrdinalIgnoreCase))
                {
                    int v = (int)Enum.Parse(enumType, n);
                    return v >= 0 && v < limit ? v : -1;
                }
            }
            return -1;
        }

        /// Total bonus of a custom building (all built copies, by level) or 0.
        internal static int BuildingBonus(string fullKey)
        {
            int id = KeyMap.Get("building", fullKey); int v;
            return id >= 0 && BuildingTotals.TryGetValue(id, out v) ? v : 0;
        }

        internal static string FullKeyOfBall(int type)
        {
            var d = BallOf(type);
            return d == null ? null : KeyMap.Full(d.Pack, "ball", d.Key);
        }
    }
}
