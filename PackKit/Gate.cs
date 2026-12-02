using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;

namespace PackKit
{
    /// Level-up gating for every pack ball.
    /// A ball is offered on level-up cards only when BOTH hold:
    ///   1. it is unlocked: the player has obtained it once (saved per slot in the side file, never in vanilla saves);
    ///   2. the run holds both parts of at least half of the ball's candidate recipes (5 per ball, so 3 of 5 by default; the share is a config value).
    /// Making a ball on the game's evolution screen always works. The unlock/recipe rule can be switched off for fusion balls in the config file.
    internal static class Gate
    {
        internal static readonly HashSet<int> Unlocked = new HashSet<int>();

        internal static bool On { get { return Core.CfgGate == null || Core.CfgGate.Value; } }

        internal static bool IsUnlocked(int type) { return Unlocked.Contains(type); }

        /// Recipes needed for a ball with `total` candidate recipes: ceil(total * RecipeShare), at least 1.
        internal static int Needed(int total)
        {
            float sh = Core.CfgShare != null ? Core.CfgShare.Value : 0.5f;
            if (sh < 0f) sh = 0f; else if (sh > 1f) sh = 1f;
            int n = (int)Math.Ceiling(total * (double)sh - 1e-6);
            return Math.Max(1, Math.Min(Math.Max(1, total), n));
        }

        /// How many of the ball's candidate recipes (all of them, not just the ones picked for this game) have both parts held.
        internal static int SatisfiedCandidates(BattleSaveData bsd, int type, out int total)
        {
            total = 0;
            var d = Content.BallOf(type);
            HeroType[][] list = null;
            if (d != null)
            {
                HeroType[][] resolved;
                bool fixedRows = d.Recipes != null || d.KeyRecipes != null;
                if (fixedRows && Registry.Recipes.TryGetValue(type, out resolved)) list = resolved;
                else if (!d.EvolutionOnly) list = d.CandidateRecipes;
            }
            if (list == null) return 0;
            total = list.Length;
            int ok = 0;
            foreach (var r in list)
            {
                if (r == null || r.Length == 0) continue;
                bool all = true;
                foreach (var part in r) if (!Holds(bsd, part)) { all = false; break; }
                if (all) ok++;
            }
            return ok;
        }

        static bool Holds(BattleSaveData bsd, HeroType part)
        {
            if (UpgradeMgr.I != null && UpgradeMgr.I.GetHero(part) != null) return true;
            if (bsd == null || bsd.Heroes == null || InfoDB.I == null || InfoDB.I.Heroes == null) return false;
            int pi = (int)part;
            if (pi < 0 || pi >= InfoDB.I.Heroes.Length) return false;
            var ui = InfoDB.I.Heroes[pi].Cast<UpgradeInfo>();
            for (int i = 0; i < bsd.Heroes.Count; i++)
            {
                var hi = bsd.Heroes[i];
                if (hi != null && (hi.Type == part || hi.ContainsComponent(ui))) return true;
            }
            return false;
        }

        /// The rule for level-up cards. Evolution balls are always gated; the config switch only frees the six fusion balls.
        internal static bool MayOffer(BattleSaveData bsd, int type)
        {
            if (!Content.IsNewHero(type)) return true;
            if (!On && !Content.IsEvolutionOnly(type)) return true;
            if (!IsUnlocked(type)) return false;
            int total;
            int ok = SatisfiedCandidates(bsd, type, out total);
            return ok >= Needed(total);
        }

        internal static void Unlock(int type)
        {
            if (!Unlocked.Add(type)) return;
            try
            {
                var line = "MFU " + type;
                if (!Side.Meta.Contains(line)) Side.Meta.Add(line);
                Side.Write();
            }
            catch (Exception e) { Core.Fail("gate unlock", e); }
            Core.L.LogInfo("PackKit: " + (Content.BallOf(type) != null ? Content.BallOf(type).Name : type.ToString()) + " unlocked for level-up cards.");
        }
    }

    /// Obtaining a new ball (evolution screen, starter ball, character) unlocks it for level-up cards, for good.
    [HarmonyPatch(typeof(UpgradeMgr), nameof(UpgradeMgr.AddHero))]
    internal static class GateUnlockPatch
    {
        static void Postfix(HeroType ht)
        {
            try
            {
                int t = (int)ht;
                if (!Content.IsNewHero(t)) return;
                Gate.Unlock(t);
            }
            catch (Exception e) { Core.Fail("gate unlock patch", e); }
        }
    }
}
