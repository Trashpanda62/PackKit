using System;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace PackKit
{
    /// Outside the evolution screen, expansion balls report IsMerged() == false so they appear in normal level-up pools,
    /// starter picks, starter-level bonuses, and Ball Blocklist's Balls tab; inside the evolution screen they expose their 2 recipes.
    [HarmonyPatch(typeof(UpgradeInfo), nameof(UpgradeInfo.IsMerged))]
    internal static class HeroIsMergedPatch
    {
        static bool Prefix(UpgradeInfo __instance, ref bool __result)
        {
            try
            {
                var hi = __instance != null ? __instance.TryCast<HeroInfo>() : null;
                if (hi == null || !Content.IsNewHero((int)hi.Type) || Content.IsEvolutionOnly((int)hi.Type)) return true;
                var lu = LevelUpUI.I;
                bool inEvo = lu != null && lu.gameObject.activeInHierarchy && lu.Type == LevelUpType.kFuser;
                __result = inEvo && hi.MergeComponents != null && hi.MergeComponents.Length > 0;
                return false;
            }
            catch { return true; }
        }
    }

    /// When acquiring an expansion ball outside the evolution screen (starter ball or normal level-up), temporarily hide MergeComponents
    /// so UpgradeMgr.AddHero does not consume any owned recipe parent ball.
    [HarmonyPatch(typeof(UpgradeMgr), nameof(UpgradeMgr.AddHero))]
    internal static class AddHeroRecipeGuardPatch
    {
        static void Prefix(HeroType ht, out Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>> __state)
        {
            __state = null;
            try
            {
                if (!Content.IsNewHero((int)ht) || InfoDB.I == null || InfoDB.I.Heroes == null) return;
                var lu = LevelUpUI.I;
                bool inEvo = lu != null && lu.gameObject.activeInHierarchy && lu.Type == LevelUpType.kFuser;
                if (inEvo) return;
                var info = InfoDB.I.Heroes[(int)ht];
                if (info != null && info.MergeComponents != null && info.MergeComponents.Length > 0)
                {
                    __state = info.MergeComponents;
                    info.MergeComponents = new Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>>(0);
                }
            }
            catch (Exception e) { Core.Fail("AddHero prefix", e); }
        }

        static Exception Finalizer(Exception __exception, HeroType ht, Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>> __state)
        {
            try
            {
                if (__state != null && InfoDB.I != null && InfoDB.I.Heroes != null && (int)ht < InfoDB.I.Heroes.Length)
                {
                    var info = InfoDB.I.Heroes[(int)ht];
                    if (info != null) info.MergeComponents = __state;
                }
            }
            catch (Exception e) { Core.Fail("AddHero finalizer", e); }
            return __exception;
        }
    }

    /// Folds owned pack passives, building fire-rate bonuses, pair bonuses and pack handlers into UpgradeMgr's aggregate stat fields.
    [HarmonyPatch(typeof(UpgradeMgr), nameof(UpgradeMgr.CalculateStats))]
    internal static class CalcPatch
    {
        static int LvlOf(BattleSaveData b, int type)
        {
            if (type < 0) return -1;
            for (int i = 0; i < b.Passives.Count; i++)
            {
                var p = b.Passives[i];
                if (p != null && (int)p.Type == type) return Math.Max(0, Math.Min(2, p.Lvl));
            }
            return -1;
        }

        static void Postfix(UpgradeMgr __instance)
        {
            try
            {
                if (Buildings.ModFireRateBonus > 0f)
                    __instance.FireRate *= (1f + Buildings.ModFireRateBonus);

                var b = BattleSaveData.I;
                if (b == null || b.Passives == null) return;
                for (int i = 0; i < b.Passives.Count; i++)
                {
                    var p = b.Passives[i];
                    if (p == null) continue;
                    var d = Content.PassiveOf((int)p.Type);
                    if (d == null || d.Apply == null) continue;
                    d.Apply(__instance, Math.Max(0, Math.Min(2, p.Lvl)));
                }
                foreach (var pr in Content.Pairs)
                {
                    if (pr.Apply == null) continue;
                    int la = LvlOf(b, Content.ResolvePassiveAny(pr.A));
                    int lb = la < 0 ? -1 : LvlOf(b, Content.ResolvePassiveAny(pr.B));
                    if (la >= 0 && lb >= 0) pr.Apply(__instance, Math.Min(la, lb));
                }
                foreach (var h in Content.CalcHandlers) h(__instance);
            }
            catch (Exception e) { Core.Fail("stats", e); }
        }
    }
}
