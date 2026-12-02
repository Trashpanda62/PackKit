using System;
using HarmonyLib;
using UnityEngine;

namespace PackKit
{
    /// Character select injection and stat multipliers for the characters of all packs.

    [HarmonyPatch(typeof(UpgradeMgr), nameof(UpgradeMgr.Start))]
    internal static class UpgradeMgrStartCharPatch
    {
        static void Postfix(UpgradeMgr __instance)
        {
            try
            {
                if (!Registry.Done) return;
                if (__instance.CurChar == null && SaveMgr.I != null && SaveMgr.I.MetaSave != null)
                {
                    int lc = (int)SaveMgr.I.MetaSave.LastChar;
                    var ci = Content.IsNewChar(lc) ? Registry.CharInfoOf(lc) : null;
                    if (ci != null) __instance.CurChar = ci;
                }
            }
            catch (Exception e) { Core.Fail("UpgradeMgr.Start", e); }
        }
    }

    [HarmonyPatch(typeof(CharSelectUI), nameof(CharSelectUI.Activate))]
    internal static class CharSelectActivatePatch
    {
        static void Postfix(CharSelectUI __instance)
        {
            try
            {
                Registry.Ensure();
                Registry.GrowSaveArrays();
                if (!Registry.Done || __instance == null || __instance.ItemPool == null || __instance.BtnGrp == null)
                    return;
                foreach (var ci in Registry.CharInfos) AddChar(__instance, ci);
            }
            catch (Exception e) { Core.Fail("CharSelectUI.Activate", e); }
        }

        static void AddChar(CharSelectUI sel, CharInfo ci)
        {
            int tp = (int)ci.Type;
            if (sel.IsSelectingFusion && UpgradeMgr.I != null && UpgradeMgr.I.CurChar != null && (int)UpgradeMgr.I.CurChar.Type == tp)
                return;

            var active = sel.ItemPool.ActiveObjs;
            if (active != null)
            {
                for (int i = 0; i < active.Count; i++)
                    if (active[i] != null && active[i].TgtInfo != null && (int)active[i].TgtInfo.Type == tp)
                        return;
            }

            var item = sel.ItemPool.Get(sel.BtnGrp.transform);
            item.Init(ci);
            int sibling = active != null ? Math.Max(0, active.Count - 1) : 0;
            if (active != null)
            {
                var m = MetaSaveData.I;
                for (int i = 0; i < active.Count; i++)
                {
                    var other = active[i];
                    if (other == null || other.Pointer == item.Pointer || other.TgtInfo == null) continue;
                    int ti = (int)other.TgtInfo.Type;
                    bool unlocked = m != null && m.Chars != null && ti >= 0 && ti < m.Chars.Length && m.Chars[ti] != null && m.Chars[ti].IsUnlocked;
                    if (!unlocked)
                    {
                        sibling = other.transform.GetSiblingIndex();
                        break;
                    }
                }
            }
            item.transform.SetSiblingIndex(sibling);

            bool selected = (!sel.IsSelectingFusion && UpgradeMgr.I != null && UpgradeMgr.I.CurChar != null && (int)UpgradeMgr.I.CurChar.Type == tp)
                || (sel.IsSelectingFusion && UpgradeMgr.I != null && UpgradeMgr.I.ComboChars != null && UpgradeMgr.I.ComboChars.Count > 0
                    && UpgradeMgr.I.ComboChars[0] != null && (int)UpgradeMgr.I.ComboChars[0].Type == tp);
            if (selected)
            {
                sel.DefaultFocus = item.Btn;
                if (item.Btn != null) item.Btn.Select();
                sel.SelectItem(item);
            }
        }
    }

    [HarmonyPatch(typeof(WorkerMgr), nameof(WorkerMgr.GetNumWorkers))]
    internal static class WorkerCountPatch
    {
        static void Postfix(ref int __result)
        {
            try
            {
                var m = SaveMgr.I != null ? SaveMgr.I.MetaSave : null;
                int used = 0;
                if (m != null && m.Chars != null)
                    for (int i = Content.CharBase; i < m.Chars.Length; i++)
                        if (m.Chars[i] != null && m.Chars[i].IsUnlocked && !Content.Chars[i - Content.CharBase].Filler) used++;
                __result = Math.Max(0, __result - used);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(LeaderboardUI), nameof(LeaderboardUI.Activate), new[] { typeof(CharType) })]
    internal static class LeaderboardCharPatch
    {
        static bool Prefix(CharType c)
        {
            return !Content.IsNewChar((int)c);
        }
    }

    /// Per-character stat multipliers from CharDef.
    [HarmonyPatch(typeof(CharBattleInst), nameof(CharBattleInst.GetBallDamageMult))]
    internal static class CharDmgMultPatch
    {
        static void Postfix(CharBattleInst __instance, ref float __result) { __result *= Mult(__instance, 0); }
        internal static float Mult(CharBattleInst c, int which)
        {
            float m = 1f;
            try
            {
                if (c == null) return 1f;
                foreach (var d in Content.Chars)
                {
                    if (d.Filler || !c.HasType((CharType)d.Type)) continue;
                    m *= which == 0 ? d.DmgMult : which == 1 ? d.ReloadMult : d.FireRateMult;
                }
            }
            catch { }
            return m;
        }
    }

    [HarmonyPatch(typeof(CharBattleInst), nameof(CharBattleInst.GetReloadTimeMult))]
    internal static class CharReloadMultPatch
    {
        static void Postfix(CharBattleInst __instance, ref float __result) { __result *= CharDmgMultPatch.Mult(__instance, 1); }
    }

    [HarmonyPatch(typeof(CharBattleInst), nameof(CharBattleInst.GetFireRateMult))]
    internal static class CharFireRateMultPatch
    {
        static void Postfix(CharBattleInst __instance, ref float __result) { __result *= CharDmgMultPatch.Mult(__instance, 2); }
    }
}
