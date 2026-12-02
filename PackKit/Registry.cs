using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace PackKit
{
    /// Builds all expansion data objects once InfoDB exists and keeps save/material/VFX arrays sized to fit them in memory.
    internal static class Registry
    {
        internal static bool Done;
        internal static readonly List<PassiveInfo> Passives = new List<PassiveInfo>();
        internal static readonly List<HeroInfo> Heroes = new List<HeroInfo>();
        internal static readonly List<BuildingInfo> Buildings = new List<BuildingInfo>();
        internal static readonly List<CharInfo> CharInfos = new List<CharInfo>();
        internal static CharInfo CharInfoOf(int type) { foreach (var c in CharInfos) if ((int)c.Type == type) return c; return null; }
        internal static string Slug(string pack, string key) { return pack == KeyMap.LegacyNs ? "xp_" + key : pack.Replace('.', '_') + "_" + key; }
        internal static readonly Dictionary<int, HeroType[][]> Recipes = new Dictionary<int, HeroType[][]>();
        static int _fails;

        internal static void Ensure()
        {
            if (Done) return;
            var db = InfoDB.I;
            if (db == null || db.Passives == null || db.Passives.Length < Content.PassiveBase) return;
            if (db.Heroes == null || db.Heroes.Length < Content.HeroBase) return;
            if (db.Chars == null || db.Chars.Length < Content.CharBase) return;
            if (db.Buildings == null || db.Buildings.Length < Content.BuildingBase) return;
            try
            {
                BuildPassives(db);
                BuildHeroes(db);
                BuildChars(db);
                BuildBuildings(db);
                GrowRuntimePools();
                Done = true;
                Core.L.LogInfo("PackKit: registered " + Heroes.Count + " balls, " + Passives.Count + " passives, " + CharInfos.Count + " characters, " + Buildings.Count + " buildings.");
            }
            catch (Exception e) { if (_fails++ < 3) Core.L.LogError("PackKit registry: " + e); }
        }

        static void BuildPassives(InfoDB db)
        {
            if (db.Passives.Length != Content.PassiveBase)
            {
                Core.L.LogWarning("Unexpected passive count " + db.Passives.Length + ", expected " + Content.PassiveBase + ". Passives skipped.");
                return;
            }
            int total = Content.PassiveBase + Content.Passives.Length;
            var arr = new Il2CppReferenceArray<PassiveInfo>(total);
            for (int i = 0; i < Content.PassiveBase; i++) arr[i] = db.Passives[i];
            foreach (var d in Content.Passives)
            {
                var src = db.Passives[d.CloneFrom];
                var c = UnityEngine.Object.Instantiate(src);
                c.name = "pk_" + Slug(d.Pack, d.Key);
                c.hideFlags = HideFlags.HideAndDontSave;
                c.Type = (PassiveType)d.Type;
                c.Slug = "pass_" + Slug(d.Pack, d.Key);
                c.Name = d.Name;
                c.Desc = d.Lvl[0];
                c.IsInGame = !d.Filler;
                c.MinVersion = 0;
                c.DLCVersion = 0;
                c.Icon = Art.Get(d.Key, src.Icon, new Color(0.9f, 0.8f, 0.3f), d.Asm);
                c.Evolutions = new Il2CppSystem.Collections.Generic.List<UpgradeInfo>();
                c.MergeComponents = new Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>>(0);

                var pl = new Il2CppReferenceArray<Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int>>(3);
                for (int l = 0; l < 3; l++)
                {
                    var m = new Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int>();
                    m[PropertyType.kBonusDamagePct] = l + 1;
                    pl[l] = m;
                }
                c.PropertiesByLvl = pl;
                var p0 = new Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int>();
                p0[PropertyType.kBonusDamagePct] = 1;
                c.Properties = p0;

                arr[d.Type] = c;
                if (!d.Filler) Passives.Add(c);
                Loc.Set(c.GetNameSlug(), d.Name);
                Loc.Set(c.GetDescSlug(), d.Lvl[0]);
                for (int l = 0; l < 3; l++) Loc.Set(c.GetUpgradeSlug(l), d.Lvl[l]);
            }
            db.Passives = arr;
        }

        static long PairKey(int a, int b) { return a < b ? ((long)a << 16) | (uint)b : ((long)b << 16) | (uint)a; }

        static void CopyPropIfPresent(HeroInfo from, Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int> dst, PropertyType pt, int fallback)
        {
            if (from != null && from.Properties != null && from.Properties.ContainsKey(pt))
                dst[pt] = from.Properties[pt];
            else if (fallback != int.MinValue)
                dst[pt] = fallback;
        }

        static void BuildHeroes(InfoDB db)
        {
            if (db.Heroes.Length != Content.HeroBase)
            {
                Core.L.LogWarning("Unexpected hero count " + db.Heroes.Length + ", expected " + Content.HeroBase + ". Balls skipped.");
                return;
            }

            // Collect all 2-ball evolution pairs already used by vanilla evolved balls
            var usedPairs = new HashSet<long>();
            var baseTypes = new List<HeroType>();
            for (int i = 0; i < Content.HeroBase; i++)
            {
                var vh = db.Heroes[i];
                if (vh == null) continue;
                bool isMerged = vh.MergeComponents != null && vh.MergeComponents.Length > 0;
                if (!isMerged && vh.IncludeInGame()) baseTypes.Add(vh.Type);
                if (isMerged)
                {
                    for (int r = 0; r < vh.MergeComponents.Length; r++)
                    {
                        var row = vh.MergeComponents[r];
                        if (row != null && row.Length == 2 && row[0] != null && row[1] != null)
                        {
                            var h0 = row[0].TryCast<HeroInfo>();
                            var h1 = row[1].TryCast<HeroInfo>();
                            if (h0 != null && h1 != null) usedPairs.Add(PairKey((int)h0.Type, (int)h1.Type));
                        }
                    }
                }
            }

            int total = Content.HeroBase + Content.Balls.Length;
            var arr = new Il2CppReferenceArray<HeroInfo>(total);
            for (int i = 0; i < Content.HeroBase; i++) arr[i] = db.Heroes[i];

            var pend = new List<KeyValuePair<HeroInfo, List<HeroType[]>>>();
            foreach (var d in Content.Balls)
            {
                var src = db.Heroes[d.CloneFrom];
                var c = UnityEngine.Object.Instantiate(src);
                c.name = "pk_ball_" + Slug(d.Pack, d.Key);
                c.hideFlags = HideFlags.HideAndDontSave;
                c.Type = (HeroType)d.Type;
                c.Slug = "hupg_" + Slug(d.Pack, d.Key);
                c.Name = d.Name;
                c.Desc = d.Lvl[0];
                c.IsInGame = !d.Filler;
                c.MinVersion = 0;
                c.DLCVersion = 0;
                c.IsVFXBorrowed = true;
                c.DmgType = d.DmgType;
                c.BallColor = d.Color;
                c.Icon = Art.Get(d.Key, src.Icon, d.Color, d.Asm);

                var ic = new Il2CppSystem.Collections.Generic.List<Color>();
                ic.Add(d.Color);
                c.IconColorList = ic;
                var vc = new Il2CppSystem.Collections.Generic.List<Color>();
                vc.Add(d.Color);
                c.VFXColorList = vc;

                var he = new Il2CppSystem.Collections.Generic.List<StatusEffectType>();
                if (d.HitEffects != null) foreach (var se in d.HitEffects) he.Add(se);
                c.HitEffects = he;
                c.AOETypes = new Il2CppSystem.Collections.Generic.List<BallAOEType>();
                c.Specials = new Il2CppSystem.Collections.Generic.List<BallSpecialType>();
                c.Evolutions = new Il2CppSystem.Collections.Generic.List<UpgradeInfo>();

                var props = new Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int>();
                if (src.Properties != null)
                {
                    var en = src.Properties.GetEnumerator();
                    while (en.MoveNext()) props[en.Current.Key] = en.Current.Value;
                }
                CopyPropIfPresent(src, props, PropertyType.kMinDamage, 6);
                CopyPropIfPresent(src, props, PropertyType.kMaxDamage, 10);

                if (d.Configure != null) { try { d.Configure(props, src); } catch (Exception ce) { Core.Fail("configure " + d.Key, ce); } }
                // Real damage knobs: the game adds kBonusDamageMin/Max to its level damage and multiplies the sum by kDamageMultiplier.
                // (The old kMinDamage/kMaxDamage copies are not read by the damage code.)
                // Hoarfrost freezes on every hit (like Glacier); the copied Freeze ball only freezes 4% of hits, which left the shatter bonus idle.
                if (d.BonusMin > 0) { props[PropertyType.kBonusDamageMin] = d.BonusMin; props[PropertyType.kBonusDamageMax] = d.BonusMax; }
                if (d.DmgMult > 0) props[PropertyType.kDamageMultiplier] = d.DmgMult;
                if (d.Poison != null)
                {
                    props[PropertyType.kMinPoisonDamage] = d.Poison[0];
                    props[PropertyType.kMaxPoisonDamage] = d.Poison[1];
                    props[PropertyType.kMaxPoisonStacks] = d.Poison[2];
                }
                if (d.Burn != null)
                {
                    props[PropertyType.kMinBurnDamage] = d.Burn[0];
                    props[PropertyType.kMaxBurnDamage] = d.Burn[1];
                    props[PropertyType.kMaxBurnStacks] = d.Burn[2];
                    props[PropertyType.kBurnLength] = d.Burn[3];
                }
                c.Properties = props;

                int nTiers = src.Tiers != null && src.Tiers.Length >= 2 ? src.Tiers.Length : 4;
                var tiers = new Il2CppReferenceArray<UpgradeTier>(nTiers);
                for (int t = 0; t < nTiers; t++)
                {
                    var ut = new UpgradeTier();
                    ut.NewProperties = new Il2CppSystem.Collections.Generic.Dictionary<PropertyType, UpgradeChange>();
                    if (d.BonusMin > 0)
                    {
                        ut.AddProperty(PropertyType.kBonusDamageMin, 1);
                        ut.AddProperty(PropertyType.kBonusDamageMax, t == 0 ? 1 : 2);
                    }
                    if (d.TierStep != null) { try { d.TierStep(ut, t); } catch (Exception te) { Core.Fail("tier " + d.Key, te); } }
                    tiers[t] = ut;
                }
                c.Tiers = tiers;
                c.OnValidate();

                // Pick 2 unused fusion recipes from base vanilla balls
                var picked = new List<HeroType[]>();
                bool fixedRows = d.Recipes != null || d.KeyRecipes != null;
                if (fixedRows)
                {
                    if (d.Recipes != null)
                        foreach (var rec in d.Recipes)
                        {
                            usedPairs.Add(PairKey((int)rec[0], (int)rec[1]));
                            picked.Add(new[] { rec[0], rec[1] });
                        }
                    if (d.KeyRecipes != null)
                        foreach (var kr in d.KeyRecipes)
                        {
                            if (kr == null || kr.Length != 2) continue;
                            int a0 = Content.ResolveBall(kr[0]), a1 = Content.ResolveBall(kr[1]);
                            if (a0 < 0 || a1 < 0 || a0 == a1) continue;
                            long kp = PairKey(a0, a1);
                            if (usedPairs.Contains(kp)) continue;
                            usedPairs.Add(kp);
                            picked.Add(new[] { (HeroType)a0, (HeroType)a1 });
                        }
                }
                else if (d.CandidateRecipes != null && !d.EvolutionOnly)
                {
                    foreach (var cand in d.CandidateRecipes)
                    {
                        if (picked.Count >= 2) break;
                        var p0 = db.Heroes[(int)cand[0]];
                        var p1 = db.Heroes[(int)cand[1]];
                        if (p0 == null || p1 == null || p0.Type == p1.Type) continue;
                        if (p0.MergeComponents != null && p0.MergeComponents.Length > 0) continue;
                        if (p1.MergeComponents != null && p1.MergeComponents.Length > 0) continue;
                        long pk = PairKey((int)cand[0], (int)cand[1]);
                        if (usedPairs.Contains(pk)) continue;
                        usedPairs.Add(pk);
                        picked.Add(new[] { cand[0], cand[1] });
                    }
                }
                for (int a = 0; !d.EvolutionOnly && !fixedRows && a < baseTypes.Count && picked.Count < 2; a++)
                {
                    for (int b = a + 1; b < baseTypes.Count && picked.Count < 2; b++)
                    {
                        long pk = PairKey((int)baseTypes[a], (int)baseTypes[b]);
                        if (usedPairs.Contains(pk)) continue;
                        usedPairs.Add(pk);
                        picked.Add(new[] { baseTypes[a], baseTypes[b] });
                    }
                }

                pend.Add(new KeyValuePair<HeroInfo, List<HeroType[]>>(c, picked));
                Recipes[d.Type] = picked.ToArray();

                arr[d.Type] = c;
                if (!d.Filler) Heroes.Add(c);
                Loc.Set(c.GetNameSlug(), d.Name);
                Loc.Set(c.GetDescSlug(), d.Lvl[0]);
                int locCount = Math.Max(3, nTiers + 1);
                for (int l = 0; l < locCount; l++)
                    Loc.Set(c.GetUpgradeSlug(l), d.Lvl[Math.Min(l, d.Lvl.Length - 1)]);
            }
            // Second pass: parts may be any registered ball, including balls of packs with higher ids.
            foreach (var kv in pend)
            {
                var c = kv.Key; var picked = kv.Value;
                if (!c.IncludeInGame()) { c.MergeComponents = new Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>>(0); continue; }
                var mc = new Il2CppReferenceArray<Il2CppReferenceArray<UpgradeInfo>>(picked.Count);
                for (int r = 0; r < picked.Count; r++)
                {
                    var row = new Il2CppReferenceArray<UpgradeInfo>(2);
                    // Parts may be our own earlier balls, which exist in arr but not yet in db.Heroes.
                    var h0 = arr[(int)picked[r][0]].Cast<UpgradeInfo>();
                    var h1 = arr[(int)picked[r][1]].Cast<UpgradeInfo>();
                    row[0] = h0;
                    row[1] = h1;
                    mc[r] = row;
                    if (h0.Evolutions != null && h0.Evolutions.Count < 4 && !h0.Evolutions.Contains(c.Cast<UpgradeInfo>()))
                        h0.Evolutions.Add(c.Cast<UpgradeInfo>());
                    if (h1.Evolutions != null && h1.Evolutions.Count < 4 && !h1.Evolutions.Contains(c.Cast<UpgradeInfo>()))
                        h1.Evolutions.Add(c.Cast<UpgradeInfo>());
                }
                c.MergeComponents = mc;
            }
            db.Heroes = arr;
        }

        static void BuildChars(InfoDB db)
        {
            if (db.Chars.Length != Content.CharBase)
            {
                Core.L.LogWarning("Unexpected char count " + db.Chars.Length + ", expected " + Content.CharBase + ". Characters skipped.");
                return;
            }
            int total = Content.CharBase + Content.Chars.Length;
            if (Content.Chars.Length == 0) return;
            var chars = new Il2CppReferenceArray<CharInfo>(total);
            for (int i = 0; i < Content.CharBase; i++) chars[i] = db.Chars[i];
            Il2CppReferenceArray<BuildingInfo> housing = null;
            if (db.CharHousing != null && db.CharHousing.Length < total)
            {
                housing = new Il2CppReferenceArray<BuildingInfo>(total);
                for (int i = 0; i < db.CharHousing.Length; i++) housing[i] = db.CharHousing[i];
            }
            foreach (var d in Content.Chars)
            {
                var src = db.Chars[0];
                var c = UnityEngine.Object.Instantiate(src);
                c.name = "pk_char_" + Slug(d.Pack, d.Key);
                c.hideFlags = HideFlags.HideAndDontSave;
                c.Type = (CharType)d.Type;
                c.Slug = "char_" + Slug(d.Pack, d.Key);
                c.Name = d.Name;
                c.FlavorDesc = d.Flavor ?? "";
                c.GameplayDesc = d.Gameplay ?? "";
                c.IsInGame = !d.Filler;
                c.MinVersion = 0;
                c.DLCVersion = 0;
                int sb = Content.ResolveBall(d.StarterBallKey);
                if (sb < 0) sb = (int)HeroType.kBurn;
                c.StarterUpgrade = db.Heroes[sb].Cast<UpgradeInfo>();
                var col = d.Color.a > 0f ? d.Color : new Color(0.95f, 0.45f, 0.2f);
                c.Icon = Art.Get(d.Key, src.Icon, col, d.Asm);
                c.IconSmall = Art.Get(d.Key, src.IconSmall, col, d.Asm);
                c.MatchmadeIcons = new Il2CppReferenceArray<Sprite>(0);
                c.Props = new Il2CppSystem.Collections.Generic.List<CharProp>();
                if (src.Stats != null)
                {
                    var st = new Il2CppStructArray<int>(src.Stats.Length);
                    for (int i = 0; i < src.Stats.Length; i++) st[i] = src.Stats[i];
                    c.Stats = st;
                }
                if (src.BattleStatWeights != null)
                {
                    var wt = new Il2CppStructArray<float>(src.BattleStatWeights.Length);
                    float sum = 0f;
                    for (int i = 0; i < src.BattleStatWeights.Length; i++) { wt[i] = src.BattleStatWeights[i]; sum += wt[i]; }
                    c.BattleStatWeights = wt;
                    c.BattleStatTotalWeight = sum;
                }
                chars[d.Type] = c;
                if (housing != null) housing[d.Type] = null;
                if (!d.Filler) CharInfos.Add(c);
                Loc.Set(c.GetNameSlug(), d.Name);
                Loc.Set(c.GetFlavorDescSlug(), d.Flavor ?? "");
                Loc.Set(c.GetGameplayDescSlug(), d.Gameplay ?? "");
            }
            db.Chars = chars;
            if (housing != null) db.CharHousing = housing;
        }

        static void BuildBuildings(InfoDB db)
        {
            if (db.Buildings.Length != Content.BuildingBase)
            {
                Core.L.LogWarning("Unexpected building count " + db.Buildings.Length + ", expected " + Content.BuildingBase + ". Buildings skipped.");
                return;
            }
            int total = Content.BuildingBase + Content.Buildings.Length;
            var arr = new Il2CppReferenceArray<BuildingInfo>(total);
            for (int i = 0; i < Content.BuildingBase; i++) arr[i] = db.Buildings[i];

            foreach (var d in Content.Buildings)
            {
                var src = db.Buildings[d.CloneFrom];
                var c = UnityEngine.Object.Instantiate(src);
                c.name = "pk_bld_" + Slug(d.Pack, d.Key);
                c.hideFlags = HideFlags.HideAndDontSave;
                c.Type = (BuildingType)d.Type;
                c.Cat = BuildingCat.kWarfare;
                c.Slug = "bld_" + Slug(d.Pack, d.Key);
                c.Name = d.Name;
                c.Desc = d.Desc;
                c.BuildDesc = d.Desc;
                c.UpgradeDesc = d.Desc;
                c.IsInGame = !d.Filler;
                c.MinVersion = 0;
                c.DLCVersion = 0;
                c.IsMeshBorrowed = true;
                c.MeshPrefab = src.MeshPrefab;
                c.IsScaffoldBorrowed = src.ScaffoldPrefab != null;
                c.ScaffoldPrefab = src.ScaffoldPrefab;
                c.BuildCost = new Cost(src.BuildCost);
                c.BaseUpgradeCost = new Cost(src.BaseUpgradeCost);
                c.Icon = Art.Get(d.Key, src.Icon, d.Color, d.Asm);
                c.LevelIcons = new Il2CppReferenceArray<Sprite>(0);

                arr[d.Type] = c;
                if (d.Filler) { Loc.Set(c.GetNameSlug(), d.Name); continue; }
                Buildings.Add(c);

                if (db.BuildingsByCat != null && db.BuildingsByCat.Length > (int)BuildingCat.kWarfare)
                    db.BuildingsByCat[(int)BuildingCat.kWarfare]?.Add(c);
                if (db.BuildingsBySubCat != null && db.BuildingsBySubCat.Length > (int)BuildingCat.kWarfare)
                {
                    var sub = db.BuildingsBySubCat[(int)BuildingCat.kWarfare];
                    if (sub != null && sub.Length > 3 && sub[3] != null) sub[3].Add(c);
                }

                Loc.Set(c.GetNameSlug(), d.Name);
                Loc.Set(c.GetDescSlug(), d.Desc);
                Loc.Set(c.GetBuildDescSlug(), d.Desc);
                Loc.Set(c.GetUpgradeDescSlug(), d.Desc);
            }
            db.Buildings = arr;
        }

        internal static void GrowRuntimePools()
        {
            int heroWant = Content.HeroBase + Content.Balls.Length;
            var mm = MatMgr.I;
            if (mm != null)
            {
                if (mm.MatBabyBallVariants != null && mm.MatBabyBallVariants.Length < heroWant)
                {
                    var a = new Il2CppReferenceArray<Material>(heroWant);
                    for (int i = 0; i < mm.MatBabyBallVariants.Length; i++) a[i] = mm.MatBabyBallVariants[i];
                    mm.MatBabyBallVariants = a;
                }
                if (mm.MatBabyTrailVariants != null && mm.MatBabyTrailVariants.Length < heroWant)
                {
                    var a = new Il2CppReferenceArray<Material>(heroWant);
                    for (int i = 0; i < mm.MatBabyTrailVariants.Length; i++) a[i] = mm.MatBabyTrailVariants[i];
                    mm.MatBabyTrailVariants = a;
                }
            }
            var fx = FXMgr.I;
            if (fx != null && fx.BallVFXPool != null && fx.BallVFXPool.Length < heroWant)
            {
                var a = new Il2CppReferenceArray<ObjectPool<BallVFXController>>(heroWant);
                for (int i = 0; i < fx.BallVFXPool.Length; i++) a[i] = fx.BallVFXPool[i];
                fx.BallVFXPool = a;
            }
        }

        internal static void GrowLevelData(LevelData ld, int charWant)
        {
            if (ld == null) return;
            if (ld.BestDifficultyByChar != null && ld.BestDifficultyByChar.Length < charWant)
            {
                var a = new Il2CppStructArray<int>(charWant);
                for (int i = 0; i < ld.BestDifficultyByChar.Length; i++) a[i] = ld.BestDifficultyByChar[i];
                ld.BestDifficultyByChar = a;
            }
            if (ld.BestTimeByChar != null && ld.BestTimeByChar.Length < charWant)
            {
                var a = new Il2CppStructArray<float>(charWant);
                for (int i = 0; i < ld.BestTimeByChar.Length; i++) a[i] = ld.BestTimeByChar[i];
                ld.BestTimeByChar = a;
            }
            if (ld.NumAttemptsByChar != null && ld.NumAttemptsByChar.Length < charWant)
            {
                var a = new Il2CppStructArray<int>(charWant);
                for (int i = 0; i < ld.NumAttemptsByChar.Length; i++) a[i] = ld.NumAttemptsByChar[i];
                ld.NumAttemptsByChar = a;
            }
            if (ld.NumAttemptsBeforeCompletionByChar != null && ld.NumAttemptsBeforeCompletionByChar.Length < charWant)
            {
                var a = new Il2CppStructArray<int>(charWant);
                for (int i = 0; i < ld.NumAttemptsBeforeCompletionByChar.Length; i++) a[i] = ld.NumAttemptsBeforeCompletionByChar[i];
                ld.NumAttemptsBeforeCompletionByChar = a;
            }
            if (ld.BestDifficultyByCharCombo != null)
            {
                if (ld.BestDifficultyByCharCombo.Length < charWant)
                {
                    var outer = new Il2CppReferenceArray<Il2CppStructArray<int>>(charWant);
                    for (int i = 0; i < charWant; i++)
                        outer[i] = i < ld.BestDifficultyByCharCombo.Length && ld.BestDifficultyByCharCombo[i] != null
                            ? ld.BestDifficultyByCharCombo[i]
                            : new Il2CppStructArray<int>(charWant);
                    ld.BestDifficultyByCharCombo = outer;
                }
                for (int i = 0; i < ld.BestDifficultyByCharCombo.Length; i++)
                {
                    var row = ld.BestDifficultyByCharCombo[i];
                    if (row == null || row.Length < charWant)
                    {
                        var nr = new Il2CppStructArray<int>(charWant);
                        if (row != null) for (int j = 0; j < row.Length; j++) nr[j] = row[j];
                        ld.BestDifficultyByCharCombo[i] = nr;
                    }
                }
            }
            if (ld.BestTimeByCharCombo != null)
            {
                if (ld.BestTimeByCharCombo.Length < charWant)
                {
                    var outer = new Il2CppReferenceArray<Il2CppStructArray<float>>(charWant);
                    for (int i = 0; i < charWant; i++)
                        outer[i] = i < ld.BestTimeByCharCombo.Length && ld.BestTimeByCharCombo[i] != null
                            ? ld.BestTimeByCharCombo[i]
                            : new Il2CppStructArray<float>(charWant);
                    ld.BestTimeByCharCombo = outer;
                }
                for (int i = 0; i < ld.BestTimeByCharCombo.Length; i++)
                {
                    var row = ld.BestTimeByCharCombo[i];
                    if (row == null || row.Length < charWant)
                    {
                        var nr = new Il2CppStructArray<float>(charWant);
                        if (row != null) for (int j = 0; j < row.Length; j++) nr[j] = row[j];
                        ld.BestTimeByCharCombo[i] = nr;
                    }
                }
            }
        }

        /// Grows per-type stat/unlock/blueprint arrays in the loaded save so the game can index them. SaveGuard trims them before every write.
        internal static void GrowSaveArrays()
        {
            if (!Done || SaveGuard.IsStripped) return;
            GrowRuntimePools();

            var m = MetaSaveData.I;
            if (m == null) return;

            int passWant = Content.PassiveBase + Content.Passives.Length;
            if (m.PassiveStats != null && m.PassiveStats.Length < passWant)
            {
                var a = new Il2CppReferenceArray<PassiveMetaStats>(passWant);
                for (int i = 0; i < passWant; i++) a[i] = i < m.PassiveStats.Length ? m.PassiveStats[i] : new PassiveMetaStats();
                m.PassiveStats = a;
            }

            int heroWant = Content.HeroBase + Content.Balls.Length;
            if (m.HeroStats != null)
            {
                if (m.HeroStats.Length < heroWant)
                {
                    var a = new Il2CppReferenceArray<HeroMetaStats>(heroWant);
                    for (int i = 0; i < heroWant; i++) a[i] = i < m.HeroStats.Length ? m.HeroStats[i] : new HeroMetaStats();
                    m.HeroStats = a;
                }
                for (int i = 0; i < m.HeroStats.Length; i++)
                {
                    var hs = m.HeroStats[i];
                    if (hs == null) { hs = new HeroMetaStats(); m.HeroStats[i] = hs; }
                    if (hs.NumCombos == null || hs.NumCombos.Length < heroWant)
                    {
                        var nc = new Il2CppStructArray<int>(heroWant);
                        if (hs.NumCombos != null) for (int j = 0; j < hs.NumCombos.Length; j++) nc[j] = hs.NumCombos[j];
                        hs.NumCombos = nc;
                    }
                }
            }

            int charWant = Content.CharBase + Content.Chars.Length;
            if (Content.Chars.Length > 0)
            {
                if (m.Chars != null && m.Chars.Length < charWant)
                {
                    var a = new Il2CppReferenceArray<CharMetaInst>(charWant);
                    for (int i = 0; i < m.Chars.Length; i++) a[i] = m.Chars[i];
                    for (int i = m.Chars.Length; i < charWant; i++)
                    {
                        var rc = new CharMetaInst((CharType)i);
                        rc.IsUnlocked = !Content.Chars[i - Content.CharBase].Filler;
                        a[i] = rc;
                    }
                    m.Chars = a;
                }
                else if (m.Chars != null)
                {
                    for (int i = Content.CharBase; i < m.Chars.Length && i < charWant; i++)
                        if (m.Chars[i] != null && !Content.Chars[i - Content.CharBase].Filler) m.Chars[i].IsUnlocked = true;
                }
            }

            int bldWant = Content.BuildingBase + Content.Buildings.Length;
            if (m.Blueprints != null && m.Blueprints.Length < bldWant)
            {
                var a = new Il2CppReferenceArray<BlueprintInst>(bldWant);
                for (int i = 0; i < m.Blueprints.Length; i++) a[i] = m.Blueprints[i];
                for (int i = Content.BuildingBase; i < bldWant; i++)
                {
                    var bp = new BlueprintInst((BuildingType)i);
                    bp.HasBlueprint = true;
                    bp.SeenInBuildMenu = false;
                    a[i] = bp;
                }
                m.Blueprints = a;
            }

            if (m.LvlData != null)
                for (int i = 0; i < m.LvlData.Length; i++) GrowLevelData(m.LvlData[i], charWant);
            if (m.NGPlusLvlData != null)
                for (int n = 0; n < m.NGPlusLvlData.Count; n++)
                {
                    var arr = m.NGPlusLvlData[n];
                    if (arr != null) for (int i = 0; i < arr.Length; i++) GrowLevelData(arr[i], charWant);
                }
        }
    }

    [HarmonyPatch(typeof(InfoDB), "Awake")]
    internal static class InfoDBAwakePatch
    {
        static void Postfix()
        {
            try { Registry.Ensure(); }
            catch (Exception e) { Core.Fail("InfoDB.Awake", e); }
        }
    }

    [HarmonyPatch(typeof(MatMgr), "Awake")]
    internal static class MatMgrAwakePatch
    {
        static void Postfix()
        {
            try { if (Registry.Done) Registry.GrowRuntimePools(); }
            catch (Exception e) { Core.Fail("MatMgr.Awake", e); }
        }
    }

    [HarmonyPatch(typeof(FXMgr), nameof(FXMgr.Awake))]
    internal static class FXMgrAwakePatch
    {
        static void Postfix()
        {
            try { if (Registry.Done) Registry.GrowRuntimePools(); }
            catch (Exception e) { Core.Fail("FXMgr.Awake", e); }
        }
    }

    [HarmonyPatch(typeof(MetaSaveData), nameof(MetaSaveData.MarkPlaythroughComplete))]
    internal static class NGPlusGrowPatch
    {
        static void Postfix()
        {
            try { Registry.GrowSaveArrays(); }
            catch (Exception e) { Core.Fail("MarkPlaythroughComplete", e); }
        }
    }
}
