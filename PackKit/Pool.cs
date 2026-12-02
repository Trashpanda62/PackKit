using System;
using System.Collections.Generic;
using HarmonyLib;

namespace PackKit
{
    /// Injects pack balls and passives into level-up/starter cards, and recipe evolutions into the evolution screen.
    [HarmonyPatch(typeof(LevelUpUI), nameof(LevelUpUI.PopulateUpgrades))]
    internal static class PopulatePatch
    {
        static int _fails;
        internal static bool Force = false;
        static readonly System.Random Rng = new System.Random();

        static bool OwnsOrContainsHero(BattleSaveData bsd, HeroInfo h)
        {
            if (UpgradeMgr.I != null && UpgradeMgr.I.GetHero(h.Type) != null) return true;
            if (bsd.Heroes != null)
            {
                var ui = h.Cast<UpgradeInfo>();
                for (int i = 0; i < bsd.Heroes.Count; i++)
                {
                    var hi = bsd.Heroes[i];
                    if (hi != null && (hi.Type == h.Type || hi.ContainsComponent(ui))) return true;
                }
            }
            return false;
        }

        static bool HasMaxSoloParent(BattleSaveData bsd, HeroType t)
        {
            if (bsd.Heroes == null) return false;
            for (int i = 0; i < bsd.Heroes.Count; i++)
            {
                var hi = bsd.Heroes[i];
                if (hi != null && hi.Type == t && hi.IsAtMaxSolo()) return true;
            }
            return false;
        }

        static void Postfix(LevelUpUI __instance)
        {
            try
            {
                if (!Registry.Done) return;
                var bsd = BattleSaveData.I;
                if (__instance == null || bsd == null) return;

                if (__instance.Type == LevelUpType.kFuser)
                {
                    InjectFuserEvolutions(__instance, bsd);
                    return;
                }

                var ch = __instance._choices;
                if (ch == null) return;

                var eligPass = CollectEligiblePassives(bsd, ch);
                var eligHero = CollectEligibleHeroes(bsd, ch);

                // If all vanilla starter items were blocked by BallBlocklist leaving _choices empty, fill from unblocked expansion items
                if (ch.Count == 0 && (__instance.Type == LevelUpType.kBonusBall || __instance.Type == LevelUpType.kBonusPassive))
                {
                    bool wantBall = __instance.Type == LevelUpType.kBonusBall;
                    int maxCards = __instance.Btns != null ? Math.Min(4, __instance.Btns.Length) : 4;
                    while (ch.Count < maxCards && (wantBall ? eligHero.Count > 0 : eligPass.Count > 0))
                    {
                        UpgradeInfo pick;
                        if (wantBall) { int k = Rng.Next(eligHero.Count); pick = eligHero[k].Cast<UpgradeInfo>(); eligHero.RemoveAt(k); }
                        else { int k = Rng.Next(eligPass.Count); pick = eligPass[k].Cast<UpgradeInfo>(); eligPass.RemoveAt(k); }
                        int slot = ch.Count;
                        if (!ChoiceRaw.Add(ch, wantBall ? UpgradeType.kHero : UpgradeType.kPassive, -1, pick, true, 0)) break;
                        RefreshCard(__instance, slot);
                    }
                    return;
                }

                int modCards = 0;
                var perPack = new Dictionary<string, int>();
                int capCards = Core.CfgMaxCards != null ? Core.CfgMaxCards.Value : 2;
                int perPackMax = Content.ActivePacks.Count > 1 ? 1 : capCards;
                int vanillaNewPass = __instance._availNewPassives != null ? __instance._availNewPassives.Count : 0;
                int vanillaNewHero = __instance._availNewHeroes != null ? __instance._availNewHeroes.Count : 0;

                for (int i = 0; i < ch.Count; i++)
                {
                    var c = ch[i];
                    if (c == null || !c.IsNew) continue;
                    if (!Force && modCards >= capCards) break;
                    if (c.Type == UpgradeType.kPassive && eligPass.Count > 0)
                    {
                        double chance = (double)eligPass.Count / (eligPass.Count + Math.Max(1, vanillaNewPass));
                        if (!Force && Rng.NextDouble() >= chance) continue;
                        int k = Rng.Next(eligPass.Count);
                        var pick = eligPass[k];
                        eligPass.RemoveAt(k);
                        var pdef = Content.PassiveOf((int)pick.Type);
                        string pk = pdef != null ? pdef.Pack : "";
                        if (!Force && perPack.ContainsKey(pk) && perPack[pk] >= perPackMax) continue;
                        if (pdef != null && pdef.Late && !Force && !LateOk(bsd)) continue;
                        if (!ChoiceRaw.Set(ch, i, UpgradeType.kPassive, -1, pick.Cast<UpgradeInfo>(), true, 0)) { eligPass.Add(pick); continue; }
                        modCards++; perPack[pk] = (perPack.ContainsKey(pk) ? perPack[pk] : 0) + 1;
                        RefreshCard(__instance, i);
                    }
                    else if (c.Type == UpgradeType.kHero && eligHero.Count > 0)
                    {
                        double chance = (double)eligHero.Count / (eligHero.Count + Math.Max(1, vanillaNewHero));
                        if (!Force && Rng.NextDouble() >= chance) continue;
                        int k = Rng.Next(eligHero.Count);
                        var pick = eligHero[k];
                        eligHero.RemoveAt(k);
                        var bdef = Content.BallOf((int)pick.Type);
                        string bk = bdef != null ? bdef.Pack : "";
                        if (!Force && perPack.ContainsKey(bk) && perPack[bk] >= perPackMax) continue;
                        if (!ChoiceRaw.Set(ch, i, UpgradeType.kHero, -1, pick.Cast<UpgradeInfo>(), true, 0)) { eligHero.Add(pick); continue; }
                        modCards++; perPack[bk] = (perPack.ContainsKey(bk) ? perPack[bk] : 0) + 1;
                        RefreshCard(__instance, i);
                    }
                }
            }
            catch (Exception e) { if (_fails++ < 3) Core.L.LogError("PackKit pool: " + e); }
        }

        /// Curse and boss-grade passives wait until the run holds at least 3 other passives.
        static bool LateOk(BattleSaveData bsd) { return bsd.Passives != null && bsd.Passives.Count >= 3; }

        static void RefreshCard(LevelUpUI lu, int i)
        {
            try
            {
                if (lu.Btns == null || i < 0 || i >= lu.Btns.Length) return;
                var bt = lu.Btns[i];
                if (bt == null) return;
                bt.gameObject.SetActive(true);
                bt.SetUpgrade(i, lu._choices[i]);
                if (bt.Btn != null) bt.Btn.SetInteractable(lu.Type != LevelUpType.kFuser);
            }
            catch (Exception e2) { Core.Fail("refresh card", e2); }
        }

        static List<PassiveInfo> CollectEligiblePassives(BattleSaveData bsd, Il2CppSystem.Collections.Generic.List<UpgradeChoice> ch)
        {
            var elig = new List<PassiveInfo>();
            foreach (var p in Registry.Passives)
            {
                if (UpgradeMgr.I != null && UpgradeMgr.I.GetPassive(p.Type) != null) continue;
                if (bsd.BanishedItems != null && bsd.BanishedItems.Contains(p.Cast<UpgradeInfo>())) continue;
                bool inChoices = false;
                for (int i = 0; i < ch.Count; i++)
                    if (ch[i] != null && ch[i].Info != null && ch[i].Info.Pointer == p.Pointer) inChoices = true;
                if (!inChoices) elig.Add(p);
            }
            return elig;
        }

        internal static List<HeroInfo> CollectEligibleHeroes(BattleSaveData bsd, Il2CppSystem.Collections.Generic.List<UpgradeChoice> ch)
        {
            var elig = new List<HeroInfo>();
            foreach (var h in Registry.Heroes)
            {
                if (!Gate.MayOffer(bsd, (int)h.Type)) continue;
                if (OwnsOrContainsHero(bsd, h)) continue;
                if (bsd.BanishedItems != null && bsd.BanishedItems.Contains(h.Cast<UpgradeInfo>())) continue;
                bool inChoices = false;
                for (int i = 0; i < ch.Count; i++)
                    if (ch[i] != null && ch[i].Info != null && ch[i].Info.Pointer == h.Pointer) inChoices = true;
                if (!inChoices) elig.Add(h);
            }
            return elig;
        }

        static void InjectFuserEvolutions(LevelUpUI lu, BattleSaveData bsd)
        {
            var merges = lu._availMerges;
            if (merges == null) return;
            bool removedCombo = false;
            bool addedAny = false;

            foreach (var h in Registry.Heroes)
            {
                if (OwnsOrContainsHero(bsd, h)) continue;
                if (bsd.BanishedItems != null && bsd.BanishedItems.Contains(h.Cast<UpgradeInfo>())) continue;
                HeroType[][] recs;
                if (!Registry.Recipes.TryGetValue((int)h.Type, out recs) || recs == null) continue;

                for (int evoIdx = 0; evoIdx < recs.Length; evoIdx++)
                {
                    var pair = recs[evoIdx];
                    if (pair == null || pair.Length != 2) continue;
                    if (!HasMaxSoloParent(bsd, pair[0]) || !HasMaxSoloParent(bsd, pair[1])) continue;

                    if (ChoiceRaw.Add(merges, UpgradeType.kHero, -1, h.Cast<UpgradeInfo>(), true, evoIdx))
                    {
                        addedAny = true;
                        if (lu._availHCombos != null)
                        {
                            for (int k = lu._availHCombos.Count - 1; k >= 0; k--)
                            {
                                var cb = lu._availHCombos[k];
                                if ((cb.H1 == pair[0] && cb.H2 == pair[1]) || (cb.H1 == pair[1] && cb.H2 == pair[0]))
                                {
                                    lu._availHCombos.RemoveAt(k);
                                    removedCombo = true;
                                }
                            }
                        }
                    }
                    break;
                }
            }

            if (addedAny && !Force && lu._rnd != null)
                ListUtl.Shuffle(merges, lu._rnd);

            if (removedCombo && lu._availHCombos != null && lu._fusionChoices != null && lu._rnd != null)
            {
                lu._fusionChoices.Clear();
                int pickCount = Math.Min(3, lu._availHCombos.Count);
                if (pickCount > 0)
                    ListUtl.PickRandomSetInRange(lu._availHCombos.Count, pickCount, lu._rnd, lu._fusionChoices);
            }
        }
    }

    // New passives require no level unlock
    [HarmonyPatch(typeof(PassiveInfo), nameof(PassiveInfo.GetRequiredLevel))]
    internal static class ReqLevelPatch
    {
        static bool Prefix(PassiveInfo __instance, ref LevelType __result)
        {
            if (!Content.IsNewPassive((int)__instance.Type)) return true;
            __result = LevelType.kNum;
            return false;
        }
    }
}
