using System;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace PackKit
{
    /// kWarfare town buildings of all packs, 3 upgrade levels (UpgradeLvl 0..2),
    /// chunk/grid registration, and bonus folding into BuildingMgr and UpgradeMgr.
    internal static class Buildings
    {
        internal static float ModFireRateBonus;
    }

    [HarmonyPatch(typeof(BuildingInst), nameof(BuildingInst.CanBeUpgraded))]
    internal static class BuildingCanUpgradePatch
    {
        static bool Prefix(BuildingInst __instance, ref bool __result)
        {
            if (__instance == null || !Content.IsNewBuilding((int)__instance.Type)) return true;
            __result = __instance.CurState == BuildingState.kNormal && __instance.UpgradeLvl < 2;
            return false;
        }
    }

    [HarmonyPatch(typeof(BuildingInfo), nameof(BuildingInfo.GetStatBonusAmt))]
    internal static class BuildingStatAmtPatch
    {
        static bool Prefix(BuildingInfo __instance, int lvl, ref int __result)
        {
            if (__instance == null) return true;
            var d = Content.BuildingOf((int)__instance.Type);
            if (d == null) return true;
            int idx = Mathf.Clamp(lvl, 0, d.BonusByLvl.Length - 1);
            __result = d.BonusByLvl[idx];
            return false;
        }
    }

    [HarmonyPatch(typeof(BuildingUtl), nameof(BuildingUtl.GetHousingUpgradeStat))]
    internal static class HousingStatPatch
    {
        static bool Prefix(BuildingType t, ref StatType __result)
        {
            if (!Content.IsNewBuilding((int)t)) return true;
            __result = StatType.kNum;
            return false;
        }
    }

    [HarmonyPatch(typeof(BuildingUtl), nameof(BuildingUtl.IsInRange))]
    internal static class BuildingInRangePatch
    {
        static bool Prefix(float startX, float startY, float range, BuildingInst tgtBld, ref bool __result)
        {
            if (tgtBld == null || !Content.IsNewBuilding((int)tgtBld.Type)) return true;
            Vector2Int ts = tgtBld.GetTileSize();
            float hx = ts.x * 0.5f * 1.125f;
            float hy = ts.y * 0.5f * 1.125f;
            __result = Mathf.Abs(tgtBld.X - startX) <= range + hx && Mathf.Abs(tgtBld.Y - startY) <= range + hy;
            return false;
        }
    }

    [HarmonyPatch(typeof(BaseGridMgr), nameof(BaseGridMgr.InitGrid))]
    internal static class BaseInitGridPatch
    {
        static void Postfix(BaseGridMgr __instance)
        {
            try
            {
                var m = MetaSaveData.I;
                if (__instance == null || m == null || m.Buildings == null || PoolMgr.I == null || PoolMgr.I.BuildingPool == null) return;
                for (int i = 0; i < m.Buildings.Count; i++)
                {
                    var b = m.Buildings[i];
                    if (b == null || !Content.IsNewBuilding((int)b.Type) || b.Obj != null) continue;
                    var obj = PoolMgr.I.BuildingPool.Get();
                    obj.Init(b, false);
                    __instance.RegisterBuilding(obj);
                    __instance.ClearCharsTouchingBuilding(obj);
                    if (BuildingMgr.I != null) BuildingMgr.I.RegisterBuildingToChunk(b, true);
                }
            }
            catch (Exception e) { Core.Fail("BaseGridMgr.InitGrid", e); }
        }
    }

    [HarmonyPatch(typeof(BuildingMgr), nameof(BuildingMgr.RegisterBuildingToChunk))]
    internal static class RegisterChunkPatch
    {
        static void Postfix(BuildingInst b, bool add)
        {
            try
            {
                if (b == null || !Content.IsNewBuilding((int)b.Type)) return;
                var m = MetaSaveData.I;
                if (m == null || m.BaseChunks == null) return;
                Vector3Int bl = b.GetBotLeftGridPos();
                int cx = bl.x / 8;
                int cy = bl.y / 6;
                if (cx >= 0 && cx < m.BaseChunks.Length && m.BaseChunks[cx] != null && cy >= 0 && cy < m.BaseChunks[cx].Length)
                {
                    var chunk = m.BaseChunks[cx][cy];
                    if (chunk != null) chunk.RegisterBuilding(b, add, true);
                }
            }
            catch (Exception e) { Core.Fail("RegisterBuildingToChunk", e); }
        }
    }

    [HarmonyPatch(typeof(BuildingMgr), nameof(BuildingMgr.CalculateBonuses))]
    internal static class CalcBuildingBonusesPatch
    {
        static void Postfix(BuildingMgr __instance)
        {
            try
            {
                Buildings.ModFireRateBonus = 0f;
                if (__instance == null) return;
                int want = Content.BuildingBase + Content.Buildings.Length;
                if (__instance.BuildingsByType != null && __instance.BuildingsByType.Length < want)
                {
                    var arr = new Il2CppReferenceArray<Il2CppSystem.Collections.Generic.List<BuildingInst>>(want);
                    for (int i = 0; i < want; i++)
                        arr[i] = i < __instance.BuildingsByType.Length && __instance.BuildingsByType[i] != null
                            ? __instance.BuildingsByType[i]
                            : new Il2CppSystem.Collections.Generic.List<BuildingInst>();
                    __instance.BuildingsByType = arr;
                }
                else if (__instance.BuildingsByType != null)
                {
                    for (int i = Content.BuildingBase; i < __instance.BuildingsByType.Length; i++)
                    {
                        if (__instance.BuildingsByType[i] == null)
                            __instance.BuildingsByType[i] = new Il2CppSystem.Collections.Generic.List<BuildingInst>();
                        else
                            __instance.BuildingsByType[i].Clear();
                    }
                }

                Content.BuildingTotals.Clear();
                var m = MetaSaveData.I;
                if (m == null || m.Buildings == null) return;

                for (int i = 0; i < m.Buildings.Count; i++)
                {
                    var b = m.Buildings[i];
                    if (b == null || !Content.IsNewBuilding((int)b.Type)) continue;
                    int t = (int)b.Type;
                    if (__instance.BuildingsByType != null && t < __instance.BuildingsByType.Length)
                        __instance.BuildingsByType[t].Add(b);
                    if (__instance.BuildingsById != null && !__instance.BuildingsById.ContainsKey(b.Id))
                        __instance.BuildingsById[b.Id] = b;

                    if (b.CurState == BuildingState.kScaffold) continue;
                    int amt = b.GetStatBonusAmt();
                    var bd = Content.BuildingOf(t);
                    string kind = bd != null ? bd.Kind : null;
                    if (kind == "rerolls") __instance.NumFreeRerolls += amt;
                    else if (kind == "firerate") Buildings.ModFireRateBonus += amt * 0.01f;
                    else if (kind == "gold") __instance.BonusGold += amt * 0.01f;
                    else if (kind == "xp") __instance.BonusXP += amt * 0.01f;
                    else if (kind == "custom") { int cur; Content.BuildingTotals.TryGetValue(t, out cur); Content.BuildingTotals[t] = cur + amt; }
                }

                if (UpgradeMgr.I != null && CharBattleInst.I != null) UpgradeMgr.I.CalculateStats();
            }
            catch (Exception e) { Core.Fail("BuildingMgr.CalculateBonuses", e); }
        }
    }
}
