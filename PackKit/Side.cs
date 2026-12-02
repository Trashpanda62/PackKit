using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace PackKit
{
    /// Side-file persistence in Application.persistentDataPath/PackKit/Packs_slot<N>.txt (migrates a declared older pack file once).
    /// Meta lines start with 'M', Battle lines start with 'B', so clearing a finished battle never wipes meta state.
    internal static class Side
    {
        internal static readonly List<string> Meta = new List<string>();
        internal static readonly List<string> Battle = new List<string>();

        internal static int Slot() { try { return PlayerPrefsMgr.sSaveSlot; } catch { return 0; } }
        internal static string PathFor(int slot) { return Path.Combine(Path.Combine(Application.persistentDataPath, "PackKit"), "Packs_slot" + slot + ".txt"); }

        internal static void Write(int slot = int.MinValue)
        {
            try
            {
                if (slot == int.MinValue) slot = Slot();
                var p = PathFor(slot);
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                var all = new List<string>(Meta.Count + Battle.Count);
                all.AddRange(Meta);
                all.AddRange(Battle);
                var tmp = p + ".tmp";
                File.WriteAllLines(tmp, all.ToArray());
                if (File.Exists(p)) File.Delete(p);
                File.Move(tmp, p);
            }
            catch (Exception e) { Core.Fail("side write", e); }
        }

        internal static void Read(int slot = int.MinValue)
        {
            Meta.Clear();
            Battle.Clear();
            try
            {
                if (slot == int.MinValue) slot = Slot();
                var p = PathFor(slot);
                if (!File.Exists(p))
                {
                    string legacy = null;
                    foreach (var lg in Core.Legacies)
                    {
                        var c = Path.Combine(Path.Combine(Application.persistentDataPath, (string)lg[1]), (string)lg[2] + "_slot" + slot + ".txt");
                        if (File.Exists(c)) { legacy = c; break; }
                    }
                    if (legacy == null) return;
                    p = legacy;   // older pack file: its ids are pinned, so its lines load as they are; the next write creates the new file
                }
                foreach (var l in File.ReadAllLines(p))
                {
                    if (string.IsNullOrWhiteSpace(l)) continue;
                    if (l[0] == 'M') Meta.Add(l);
                    else if (l[0] == 'B') Battle.Add(l);
                }
            }
            catch (Exception e) { Core.Fail("side read", e); }
        }

        internal static void ClearBattle()
        {
            if (Battle.Count == 0) return;
            Battle.Clear();
            Write();
        }

        internal static string[] Fields(string line) { return line.Split(' '); }
    }

    /// Strips every modded ID, object, and grown array out of MetaSaveData and BattleSaveData for the duration of disk writes,
    /// saving them to the side file, and restores everything in memory in the Finalizer.
    internal static class SaveGuard
    {
        internal static bool IsStripped => _depth > 0;
        static int _depth;

        // Meta snapshot state
        static MetaSaveData _meta;
        static Il2CppReferenceArray<PassiveMetaStats> _bigPassiveStats;
        static Il2CppReferenceArray<HeroMetaStats> _bigHeroStats;
        static readonly List<Il2CppStructArray<int>> _bigNumCombos = new List<Il2CppStructArray<int>>();
        static Il2CppReferenceArray<CharMetaInst> _bigChars;
        static CharType _origLastChar;
        static readonly List<KeyValuePair<int, KeyValuePair<CharType, int>>> _bonusChars = new List<KeyValuePair<int, KeyValuePair<CharType, int>>>();
        static Il2CppReferenceArray<BlueprintInst> _bigBlueprints;
        static readonly List<KeyValuePair<int, BuildingInst>> _buildings = new List<KeyValuePair<int, BuildingInst>>();
        static readonly List<KeyValuePair<BuildingInst, int>> _workerChars = new List<KeyValuePair<BuildingInst, int>>();
        static readonly List<KeyValuePair<BuildingInst, List<int>>> _launcherHits = new List<KeyValuePair<BuildingInst, List<int>>>();

        class LvlDataSnap
        {
            public LevelData Target;
            public Il2CppStructArray<int> Diff, Attempts, AttemptsBefore;
            public Il2CppStructArray<float> Time;
            public Il2CppReferenceArray<Il2CppStructArray<int>> DiffCombo;
            public Il2CppReferenceArray<Il2CppStructArray<float>> TimeCombo;
        }
        static readonly List<LvlDataSnap> _lvlSnaps = new List<LvlDataSnap>();

        // Battle snapshot state
        static BattleSaveData _battle;
        static CharType _origBattleChar;
        static readonly List<KeyValuePair<int, CharType>> _battleComboChars = new List<KeyValuePair<int, CharType>>();
        static readonly List<KeyValuePair<int, HeroInst>> _heroes = new List<KeyValuePair<int, HeroInst>>();
        static readonly List<KeyValuePair<HeroInst, List<HeroType>>> _heroCombined = new List<KeyValuePair<HeroInst, List<HeroType>>>();
        static readonly List<KeyValuePair<int, HeroInst>> _oldHeroes = new List<KeyValuePair<int, HeroInst>>();
        static readonly List<KeyValuePair<int, PassiveInst>> _passives = new List<KeyValuePair<int, PassiveInst>>();
        static readonly List<KeyValuePair<int, HeroCombo>> _ignoredFusions = new List<KeyValuePair<int, HeroCombo>>();
        static readonly List<KeyValuePair<int, UpgradeInfo>> _banished = new List<KeyValuePair<int, UpgradeInfo>>();

        internal static void Install(Harmony h)
        {
            var pre = new HarmonyMethod(typeof(SaveGuard), nameof(Prefix));
            var fin = new HarmonyMethod(typeof(SaveGuard), nameof(Finalizer));
            h.Patch(AccessTools.Method(typeof(SaveMgr), nameof(SaveMgr.SaveDataToPath)), prefix: pre, finalizer: fin);
            h.Patch(AccessTools.Method(typeof(SaveMgr), nameof(SaveMgr.SaveDataToPathSafe)), prefix: pre, finalizer: fin);
            h.Patch(AccessTools.Method(typeof(SaveMgr), nameof(SaveMgr.SaveBattle)), prefix: new HarmonyMethod(typeof(SaveGuard), nameof(PrefixBattle)), finalizer: fin);
            h.Patch(AccessTools.Method(typeof(SaveMgr), nameof(SaveMgr.SaveMeta)), prefix: new HarmonyMethod(typeof(SaveGuard), nameof(PrefixMeta)), finalizer: fin);
        }

        static void PrefixBattle() { var sm = SaveMgr.I; Strip(sm != null ? sm.BattleSave : null); }
        static void PrefixMeta() { var sm = SaveMgr.I; Strip(sm != null ? sm.MetaSave : null); }
        static void Prefix(Il2CppSystem.Object sav) { Strip(sav); }

        /// One line per registered id so a lost PackIds.json can be rebuilt from any side file.
        static void AddKeyLines()
        {
            foreach (var d in Content.Balls) if (!d.Filler) Side.Meta.Add("MKEY ball " + d.Type + " " + KeyMap.Full(d.Pack, "ball", d.Key));
            foreach (var d in Content.Passives) if (!d.Filler) Side.Meta.Add("MKEY passive " + d.Type + " " + KeyMap.Full(d.Pack, "passive", d.Key));
            foreach (var d in Content.Chars) if (!d.Filler) Side.Meta.Add("MKEY char " + d.Type + " " + KeyMap.Full(d.Pack, "char", d.Key));
            foreach (var d in Content.Buildings) if (!d.Filler) Side.Meta.Add("MKEY building " + d.Type + " " + KeyMap.Full(d.Pack, "building", d.Key));
        }

        static void StripLevelData(LevelData ld, int ngIdx, int lvlIdx)
        {
            if (ld == null) return;
            bool hasMod = (ld.BestDifficultyByChar != null && ld.BestDifficultyByChar.Length > Content.CharBase)
                || (ld.BestTimeByChar != null && ld.BestTimeByChar.Length > Content.CharBase)
                || (ld.NumAttemptsByChar != null && ld.NumAttemptsByChar.Length > Content.CharBase)
                || (ld.NumAttemptsBeforeCompletionByChar != null && ld.NumAttemptsBeforeCompletionByChar.Length > Content.CharBase)
                || (ld.BestDifficultyByCharCombo != null && ld.BestDifficultyByCharCombo.Length > Content.CharBase);
            if (!hasMod) return;

            for (int ct = Content.CharBase; ct < Content.CharBase + Content.Chars.Length; ct++)
            {
                int bd = ld.BestDifficultyByChar != null && ld.BestDifficultyByChar.Length > ct ? ld.BestDifficultyByChar[ct] : 0;
                float bt = ld.BestTimeByChar != null && ld.BestTimeByChar.Length > ct ? ld.BestTimeByChar[ct] : 0f;
                int at = ld.NumAttemptsByChar != null && ld.NumAttemptsByChar.Length > ct ? ld.NumAttemptsByChar[ct] : 0;
                int ab = ld.NumAttemptsBeforeCompletionByChar != null && ld.NumAttemptsBeforeCompletionByChar.Length > ct ? ld.NumAttemptsBeforeCompletionByChar[ct] : 0;
                if (bd != 0 || bt != 0f || at != 0 || ab != 0)
                    Side.Meta.Add("MLC " + ngIdx + " " + lvlIdx + " " + ct + " " + bd + " " + bt.ToString("R", CultureInfo.InvariantCulture) + " " + at + " " + ab);
            }

            var snap = new LvlDataSnap {
                Target = ld, Diff = ld.BestDifficultyByChar, Time = ld.BestTimeByChar,
                Attempts = ld.NumAttemptsByChar, AttemptsBefore = ld.NumAttemptsBeforeCompletionByChar,
                DiffCombo = ld.BestDifficultyByCharCombo, TimeCombo = ld.BestTimeByCharCombo
            };
            _lvlSnaps.Add(snap);

            if (ld.BestDifficultyByChar != null && ld.BestDifficultyByChar.Length > Content.CharBase)
            {
                var a = new Il2CppStructArray<int>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++) a[i] = ld.BestDifficultyByChar[i];
                ld.BestDifficultyByChar = a;
            }
            if (ld.BestTimeByChar != null && ld.BestTimeByChar.Length > Content.CharBase)
            {
                var a = new Il2CppStructArray<float>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++) a[i] = ld.BestTimeByChar[i];
                ld.BestTimeByChar = a;
            }
            if (ld.NumAttemptsByChar != null && ld.NumAttemptsByChar.Length > Content.CharBase)
            {
                var a = new Il2CppStructArray<int>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++) a[i] = ld.NumAttemptsByChar[i];
                ld.NumAttemptsByChar = a;
            }
            if (ld.NumAttemptsBeforeCompletionByChar != null && ld.NumAttemptsBeforeCompletionByChar.Length > Content.CharBase)
            {
                var a = new Il2CppStructArray<int>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++) a[i] = ld.NumAttemptsBeforeCompletionByChar[i];
                ld.NumAttemptsBeforeCompletionByChar = a;
            }
            if (ld.BestDifficultyByCharCombo != null)
            {
                var outer = new Il2CppReferenceArray<Il2CppStructArray<int>>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++)
                {
                    var row = i < ld.BestDifficultyByCharCombo.Length ? ld.BestDifficultyByCharCombo[i] : null;
                    var nr = new Il2CppStructArray<int>(Content.CharBase);
                    if (row != null) for (int j = 0; j < Math.Min(Content.CharBase, row.Length); j++) nr[j] = row[j];
                    outer[i] = nr;
                }
                ld.BestDifficultyByCharCombo = outer;
            }
            if (ld.BestTimeByCharCombo != null)
            {
                var outer = new Il2CppReferenceArray<Il2CppStructArray<float>>(Content.CharBase);
                for (int i = 0; i < Content.CharBase; i++)
                {
                    var row = i < ld.BestTimeByCharCombo.Length ? ld.BestTimeByCharCombo[i] : null;
                    var nr = new Il2CppStructArray<float>(Content.CharBase);
                    if (row != null) for (int j = 0; j < Math.Min(Content.CharBase, row.Length); j++) nr[j] = row[j];
                    outer[i] = nr;
                }
                ld.BestTimeByCharCombo = outer;
            }
        }

        static void Strip(Il2CppSystem.Object sav)
        {
            try
            {
                if (_depth++ > 0 || sav == null) return;

                var m = sav.TryCast<MetaSaveData>();
                if (m != null)
                {
                    _meta = m;
                    Side.Meta.Clear();
                    Side.Meta.Add("MVER 2");
                    AddKeyLines();
                    foreach (int ut in Gate.Unlocked) Side.Meta.Add("MFU " + ut);

                    // 1. LastChar
                    _origLastChar = m.LastChar;
                    if (Content.IsNewChar((int)m.LastChar))
                    {
                        Side.Meta.Add("MC " + (int)m.LastChar);
                        m.LastChar = CharType.kDefault;
                    }

                    // 2. Chars array
                    if (m.Chars != null && m.Chars.Length > Content.CharBase)
                    {
                        _bigChars = m.Chars;
                        for (int i = Content.CharBase; i < _bigChars.Length; i++)
                        {
                            var c = _bigChars[i];
                            if (c == null) continue;
                            var bs = c.BonusStats;
                            string statsCsv = bs != null && bs.Length >= 6
                                ? bs[0] + "," + bs[1] + "," + bs[2] + "," + bs[3] + "," + bs[4] + "," + bs[5]
                                : "0,0,0,0,0,0";
                            Side.Meta.Add("MCH " + i + " " + c.Lvl + " " + c.CurXP + " " + statsCsv);
                        }
                        var trimmed = new Il2CppReferenceArray<CharMetaInst>(Content.CharBase);
                        for (int i = 0; i < Content.CharBase; i++) trimmed[i] = _bigChars[i];
                        m.Chars = trimmed;
                    }

                    // 3. BonusChars + BonusCharAmt & unlock/worker orders
                    _bonusChars.Clear();
                    if (m.BonusChars != null && m.BonusCharAmt != null)
                    {
                        for (int i = m.BonusChars.Count - 1; i >= 0; i--)
                        {
                            if (Content.IsNewChar((int)m.BonusChars[i]))
                            {
                                int amt = i < m.BonusCharAmt.Count ? m.BonusCharAmt[i] : 0;
                                _bonusChars.Add(new KeyValuePair<int, KeyValuePair<CharType, int>>(i, new KeyValuePair<CharType, int>(m.BonusChars[i], amt)));
                                Side.Meta.Add("MBC " + (int)m.BonusChars[i] + " " + amt);
                                m.BonusChars.RemoveAt(i);
                                if (i < m.BonusCharAmt.Count) m.BonusCharAmt.RemoveAt(i);
                            }
                        }
                    }
                    if (m.CharUnlockOrder != null)
                        for (int i = m.CharUnlockOrder.Count - 1; i >= 0; i--)
                            if (Content.IsNewChar((int)m.CharUnlockOrder[i])) m.CharUnlockOrder.RemoveAt(i);
                    if (m.CharWorkerOrder != null)
                        for (int i = m.CharWorkerOrder.Count - 1; i >= 0; i--)
                            if (Content.IsNewChar((int)m.CharWorkerOrder[i])) m.CharWorkerOrder.RemoveAt(i);

                    // 4. Buildings + vanilla building refs
                    _buildings.Clear();
                    _workerChars.Clear();
                    _launcherHits.Clear();
                    var modBldIds = new HashSet<int>();
                    if (m.Buildings != null)
                    {
                        for (int i = 0; i < m.Buildings.Count; i++)
                        {
                            var bi = m.Buildings[i];
                            if (bi != null && Content.IsNewBuilding((int)bi.Type))
                            {
                                modBldIds.Add(bi.Id);
                                _buildings.Add(new KeyValuePair<int, BuildingInst>(i, bi));
                                var sp = bi.ResourcesSpent != null ? bi.ResourcesSpent.Num : null;
                                string costCsv = sp != null && sp.Length >= 5
                                    ? sp[0] + "," + sp[1] + "," + sp[2] + "," + sp[3] + "," + sp[4]
                                    : "0,0,0,0,0";
                                Side.Meta.Add(string.Format(CultureInfo.InvariantCulture,
                                    "MB {0} {1} {2:R} {3:R} {4} {5} {6} {7} {8}",
                                    bi.Id, (int)bi.Type, bi.X, bi.Y, bi.Rotation, bi.UpgradeLvl, bi.UpgradePts, (int)bi.CurState, costCsv));
                            }
                        }
                        for (int k = _buildings.Count - 1; k >= 0; k--)
                            m.Buildings.RemoveAt(_buildings[k].Key);

                        for (int i = 0; i < m.Buildings.Count; i++)
                        {
                            var vb = m.Buildings[i];
                            if (vb == null) continue;
                            if (Content.IsNewChar(vb.WorkerChar))
                            {
                                _workerChars.Add(new KeyValuePair<BuildingInst, int>(vb, vb.WorkerChar));
                                vb.WorkerChar = -1;
                            }
                            if (modBldIds.Count > 0 && vb.LauncherHitBuildings != null && vb.LauncherHitBuildings.Count > 0)
                            {
                                bool anyHit = false;
                                for (int h = 0; h < vb.LauncherHitBuildings.Count; h++)
                                    if (modBldIds.Contains(vb.LauncherHitBuildings[h])) { anyHit = true; break; }
                                if (anyHit)
                                {
                                    var orig = new List<int>(vb.LauncherHitBuildings.Count);
                                    for (int h = 0; h < vb.LauncherHitBuildings.Count; h++) orig.Add(vb.LauncherHitBuildings[h]);
                                    _launcherHits.Add(new KeyValuePair<BuildingInst, List<int>>(vb, orig));
                                    for (int h = vb.LauncherHitBuildings.Count - 1; h >= 0; h--)
                                        if (modBldIds.Contains(vb.LauncherHitBuildings[h])) vb.LauncherHitBuildings.RemoveAt(h);
                                }
                            }
                        }
                    }

                    // 5. Blueprints
                    if (m.Blueprints != null && m.Blueprints.Length > Content.BuildingBase)
                    {
                        _bigBlueprints = m.Blueprints;
                        for (int i = Content.BuildingBase; i < _bigBlueprints.Length; i++)
                        {
                            var bp = _bigBlueprints[i];
                            if (bp != null && bp.SeenInBuildMenu)
                                Side.Meta.Add("MBP " + i + " 1");
                        }
                        var a = new Il2CppReferenceArray<BlueprintInst>(Content.BuildingBase);
                        for (int i = 0; i < Content.BuildingBase; i++) a[i] = _bigBlueprints[i];
                        m.Blueprints = a;
                    }

                    // 6. HeroStats + nested NumCombos
                    _bigNumCombos.Clear();
                    if (m.HeroStats != null && m.HeroStats.Length >= Content.HeroBase)
                    {
                        if (m.HeroStats.Length > Content.HeroBase)
                        {
                            _bigHeroStats = m.HeroStats;
                            for (int i = Content.HeroBase; i < _bigHeroStats.Length; i++)
                            {
                                var hs = _bigHeroStats[i];
                                if (hs != null && (hs.NumObtained > 0 || hs.NumUpgraded > 0 || hs.TotalDamage > 0 || hs.NumNewRejected > 0))
                                    Side.Meta.Add("MHS " + i + " " + hs.NumObtained + " " + hs.NumUpgraded + " " + hs.NumNewRejected + " "
                                        + hs.NumUpgradeRejected + " " + hs.NumCompletedRuns + " " + hs.TotalLaunches + " " + hs.TotalDamage);
                            }
                            var a = new Il2CppReferenceArray<HeroMetaStats>(Content.HeroBase);
                            for (int i = 0; i < Content.HeroBase; i++) a[i] = _bigHeroStats[i];
                            m.HeroStats = a;
                        }
                        for (int i = 0; i < Content.HeroBase; i++)
                        {
                            var hs = m.HeroStats[i];
                            if (hs != null && hs.NumCombos != null && hs.NumCombos.Length > Content.HeroBase)
                            {
                                _bigNumCombos.Add(hs.NumCombos);
                                var nc = new Il2CppStructArray<int>(Content.HeroBase);
                                for (int j = 0; j < Content.HeroBase; j++) nc[j] = hs.NumCombos[j];
                                hs.NumCombos = nc;
                            }
                            else
                            {
                                _bigNumCombos.Add(null);
                            }
                        }
                    }

                    // 7. PassiveStats
                    if (m.PassiveStats != null && m.PassiveStats.Length > Content.PassiveBase)
                    {
                        _bigPassiveStats = m.PassiveStats;
                        for (int i = Content.PassiveBase; i < _bigPassiveStats.Length; i++)
                        {
                            var ps = _bigPassiveStats[i];
                            if (ps != null && (ps.NumObtained > 0 || ps.NumUpgraded > 0 || ps.NumNewRejected > 0))
                                Side.Meta.Add("MPS " + i + " " + ps.NumObtained + " " + ps.NumUpgraded + " " + ps.NumCompletedRuns + " "
                                    + ps.NumNewRejected + " " + ps.NumUpgradeRejected);
                        }
                        var a = new Il2CppReferenceArray<PassiveMetaStats>(Content.PassiveBase);
                        for (int i = 0; i < Content.PassiveBase; i++) a[i] = _bigPassiveStats[i];
                        m.PassiveStats = a;
                    }

                    // 8. LvlData & NGPlusLvlData
                    _lvlSnaps.Clear();
                    if (m.LvlData != null)
                        for (int i = 0; i < m.LvlData.Length; i++) StripLevelData(m.LvlData[i], -1, i);
                    if (m.NGPlusLvlData != null)
                        for (int n = 0; n < m.NGPlusLvlData.Count; n++)
                        {
                            var arr = m.NGPlusLvlData[n];
                            if (arr != null) for (int i = 0; i < arr.Length; i++) StripLevelData(arr[i], n, i);
                        }

                    Side.Write();
                }

                var b = sav.TryCast<BattleSaveData>();
                if (b != null)
                {
                    _battle = b;
                    Side.Battle.Clear();

                    // 1. CurChar + CombinedTypes
                    _origBattleChar = CharType.kDefault;
                    _battleComboChars.Clear();
                    if (b.CurChar != null)
                    {
                        _origBattleChar = b.CurChar.Type;
                        var modCombos = new List<string>();
                        if (b.CurChar.CombinedTypes != null)
                        {
                            for (int i = b.CurChar.CombinedTypes.Count - 1; i >= 0; i--)
                            {
                                var ct = b.CurChar.CombinedTypes[i];
                                if (Content.IsNewChar((int)ct))
                                {
                                    _battleComboChars.Add(new KeyValuePair<int, CharType>(i, ct));
                                    modCombos.Add(((int)ct).ToString());
                                    b.CurChar.CombinedTypes.RemoveAt(i);
                                }
                            }
                        }
                        if (Content.IsNewChar((int)_origBattleChar) || modCombos.Count > 0)
                        {
                            Side.Battle.Add("BC " + (int)_origBattleChar + " " + (modCombos.Count > 0 ? string.Join(",", modCombos.ToArray()) : "-"));
                            if (Content.IsNewChar((int)_origBattleChar))
                                b.CurChar.Type = CharType.kDefault;
                        }
                    }

                    // 2. Heroes + CombinedHeroes
                    _heroes.Clear();
                    _heroCombined.Clear();
                    if (b.Heroes != null)
                    {
                        for (int i = 0; i < b.Heroes.Count; i++)
                        {
                            var h = b.Heroes[i];
                            if (h == null) continue;
                            if (Content.IsNewHero((int)h.Type))
                            {
                                _heroes.Add(new KeyValuePair<int, HeroInst>(i, h));
                                var cc = new List<string>();
                                if (h.CombinedHeroes != null)
                                    for (int j = 0; j < h.CombinedHeroes.Count; j++) cc.Add(((int)h.CombinedHeroes[j]).ToString());
                                Side.Battle.Add("BH " + i + " " + (int)h.Type + " " + h.Lvl + " " + (cc.Count > 0 ? string.Join(",", cc.ToArray()) : "-"));
                            }
                            else if (h.CombinedHeroes != null && h.CombinedHeroes.Count > 0)
                            {
                                bool hasMod = false;
                                for (int j = 0; j < h.CombinedHeroes.Count; j++)
                                    if (Content.IsNewHero((int)h.CombinedHeroes[j])) { hasMod = true; break; }
                                if (hasMod)
                                {
                                    var snapshot = new List<HeroType>();
                                    for (int j = 0; j < h.CombinedHeroes.Count; j++) snapshot.Add(h.CombinedHeroes[j]);
                                    _heroCombined.Add(new KeyValuePair<HeroInst, List<HeroType>>(h, snapshot));
                                    for (int j = h.CombinedHeroes.Count - 1; j >= 0; j--)
                                    {
                                        if (Content.IsNewHero((int)h.CombinedHeroes[j]))
                                        {
                                            Side.Battle.Add("BHC " + i + " " + (int)h.CombinedHeroes[j]);
                                            h.CombinedHeroes.RemoveAt(j);
                                        }
                                    }
                                }
                            }
                        }
                        for (int k = _heroes.Count - 1; k >= 0; k--)
                            b.Heroes.RemoveAt(_heroes[k].Key);
                    }

                    // 3. OldHeroes & IgnoredFusions
                    _oldHeroes.Clear();
                    if (b.OldHeroes != null)
                    {
                        for (int i = 0; i < b.OldHeroes.Count; i++)
                        {
                            var oh = b.OldHeroes[i];
                            if (oh == null) continue;
                            bool mod = Content.IsNewHero((int)oh.Type);
                            if (!mod && oh.CombinedHeroes != null)
                                for (int j = 0; j < oh.CombinedHeroes.Count; j++)
                                    if (Content.IsNewHero((int)oh.CombinedHeroes[j])) { mod = true; break; }
                            if (mod) _oldHeroes.Add(new KeyValuePair<int, HeroInst>(i, oh));
                        }
                        for (int k = _oldHeroes.Count - 1; k >= 0; k--)
                            b.OldHeroes.RemoveAt(_oldHeroes[k].Key);
                    }

                    _ignoredFusions.Clear();
                    if (b.IgnoredFusions != null)
                    {
                        for (int i = 0; i < b.IgnoredFusions.Count; i++)
                        {
                            var fc = b.IgnoredFusions[i];
                            if (Content.IsNewHero((int)fc.H1) || Content.IsNewHero((int)fc.H2))
                                _ignoredFusions.Add(new KeyValuePair<int, HeroCombo>(i, fc));
                        }
                        for (int k = _ignoredFusions.Count - 1; k >= 0; k--)
                            b.IgnoredFusions.RemoveAt(_ignoredFusions[k].Key);
                    }

                    // 4. Passives
                    _passives.Clear();
                    if (b.Passives != null)
                    {
                        for (int i = 0; i < b.Passives.Count; i++)
                        {
                            var p = b.Passives[i];
                            if (p != null && Content.IsNewPassive((int)p.Type))
                            {
                                _passives.Add(new KeyValuePair<int, PassiveInst>(i, p));
                                Side.Battle.Add("BP " + i + " " + (int)p.Type + " " + p.Lvl);
                            }
                        }
                        for (int k = _passives.Count - 1; k >= 0; k--)
                            b.Passives.RemoveAt(_passives[k].Key);
                    }

                    // 5. BanishedItems (strip runtime ScriptableObjects!)
                    _banished.Clear();
                    if (b.BanishedItems != null)
                    {
                        for (int i = 0; i < b.BanishedItems.Count; i++)
                        {
                            var u = b.BanishedItems[i];
                            if (u == null) continue;
                            var hi = u.TryCast<HeroInfo>();
                            if (hi != null && Content.IsNewHero((int)hi.Type))
                            {
                                _banished.Add(new KeyValuePair<int, UpgradeInfo>(i, u));
                                Side.Battle.Add("BB 0 " + (int)hi.Type);
                                continue;
                            }
                            var pi = u.TryCast<PassiveInfo>();
                            if (pi != null && Content.IsNewPassive((int)pi.Type))
                            {
                                _banished.Add(new KeyValuePair<int, UpgradeInfo>(i, u));
                                Side.Battle.Add("BB 1 " + (int)pi.Type);
                            }
                        }
                        for (int k = _banished.Count - 1; k >= 0; k--)
                            b.BanishedItems.RemoveAt(_banished[k].Key);
                    }

                    if (b.FoundBlueprints != null)
                        for (int i = b.FoundBlueprints.Count - 1; i >= 0; i--)
                            if (Content.IsNewBuilding((int)b.FoundBlueprints[i])) b.FoundBlueprints.RemoveAt(i);
                    if (b.QueuedFoundBlueprints != null)
                        for (int i = b.QueuedFoundBlueprints.Count - 1; i >= 0; i--)
                            if (Content.IsNewBuilding((int)b.QueuedFoundBlueprints[i])) b.QueuedFoundBlueprints.RemoveAt(i);

                    Side.Write();
                }
            }
            catch (Exception e) { Core.Fail("save guard", e); }
        }

        static Exception Finalizer(Exception __exception)
        {
            try
            {
                if (--_depth > 0) return __exception;
                _depth = 0;

                if (_meta != null)
                {
                    if (Content.IsNewChar((int)_origLastChar)) _meta.LastChar = _origLastChar;
                    if (_bigChars != null) { _meta.Chars = _bigChars; _bigChars = null; }
                    if (_bonusChars.Count > 0 && _meta.BonusChars != null && _meta.BonusCharAmt != null)
                    {
                        for (int k = _bonusChars.Count - 1; k >= 0; k--)
                        {
                            int idx = Math.Min(_bonusChars[k].Key, _meta.BonusChars.Count);
                            _meta.BonusChars.Insert(idx, _bonusChars[k].Value.Key);
                            _meta.BonusCharAmt.Insert(Math.Min(idx, _meta.BonusCharAmt.Count), _bonusChars[k].Value.Value);
                        }
                        _bonusChars.Clear();
                    }
                    if (_meta.Buildings != null)
                    {
                        foreach (var wc in _workerChars) wc.Key.WorkerChar = wc.Value;
                        _workerChars.Clear();
                        foreach (var lh in _launcherHits)
                        {
                            lh.Key.LauncherHitBuildings.Clear();
                            foreach (var id in lh.Value) lh.Key.LauncherHitBuildings.Add(id);
                        }
                        _launcherHits.Clear();
                        for (int k = 0; k < _buildings.Count; k++)
                            _meta.Buildings.Insert(Math.Min(_buildings[k].Key, _meta.Buildings.Count), _buildings[k].Value);
                        _buildings.Clear();
                    }
                    if (_bigBlueprints != null) { _meta.Blueprints = _bigBlueprints; _bigBlueprints = null; }
                    if (_meta.HeroStats != null)
                    {
                        for (int i = 0; i < Math.Min(_bigNumCombos.Count, _meta.HeroStats.Length); i++)
                            if (_bigNumCombos[i] != null && _meta.HeroStats[i] != null)
                                _meta.HeroStats[i].NumCombos = _bigNumCombos[i];
                        _bigNumCombos.Clear();
                    }
                    if (_bigHeroStats != null) { _meta.HeroStats = _bigHeroStats; _bigHeroStats = null; }
                    if (_bigPassiveStats != null) { _meta.PassiveStats = _bigPassiveStats; _bigPassiveStats = null; }
                    foreach (var s in _lvlSnaps)
                    {
                        if (s.Target == null) continue;
                        s.Target.BestDifficultyByChar = s.Diff;
                        s.Target.BestTimeByChar = s.Time;
                        s.Target.NumAttemptsByChar = s.Attempts;
                        s.Target.NumAttemptsBeforeCompletionByChar = s.AttemptsBefore;
                        s.Target.BestDifficultyByCharCombo = s.DiffCombo;
                        s.Target.BestTimeByCharCombo = s.TimeCombo;
                    }
                    _lvlSnaps.Clear();
                    _meta = null;
                }

                if (_battle != null)
                {
                    if (_battle.CurChar != null)
                    {
                        if (Content.IsNewChar((int)_origBattleChar)) _battle.CurChar.Type = _origBattleChar;
                        if (_battleComboChars.Count > 0 && _battle.CurChar.CombinedTypes != null)
                        {
                            for (int k = _battleComboChars.Count - 1; k >= 0; k--)
                                _battle.CurChar.CombinedTypes.Insert(Math.Min(_battleComboChars[k].Key, _battle.CurChar.CombinedTypes.Count), _battleComboChars[k].Value);
                            _battleComboChars.Clear();
                        }
                    }
                    if (_battle.Heroes != null)
                    {
                        foreach (var hc in _heroCombined)
                        {
                            hc.Key.CombinedHeroes.Clear();
                            foreach (var t in hc.Value) hc.Key.CombinedHeroes.Add(t);
                        }
                        _heroCombined.Clear();
                        for (int k = 0; k < _heroes.Count; k++)
                            _battle.Heroes.Insert(Math.Min(_heroes[k].Key, _battle.Heroes.Count), _heroes[k].Value);
                        _heroes.Clear();
                    }
                    if (_battle.OldHeroes != null)
                    {
                        for (int k = 0; k < _oldHeroes.Count; k++)
                            _battle.OldHeroes.Insert(Math.Min(_oldHeroes[k].Key, _battle.OldHeroes.Count), _oldHeroes[k].Value);
                        _oldHeroes.Clear();
                    }
                    if (_battle.IgnoredFusions != null)
                    {
                        for (int k = 0; k < _ignoredFusions.Count; k++)
                            _battle.IgnoredFusions.Insert(Math.Min(_ignoredFusions[k].Key, _battle.IgnoredFusions.Count), _ignoredFusions[k].Value);
                        _ignoredFusions.Clear();
                    }
                    if (_battle.Passives != null)
                    {
                        for (int k = 0; k < _passives.Count; k++)
                            _battle.Passives.Insert(Math.Min(_passives[k].Key, _battle.Passives.Count), _passives[k].Value);
                        _passives.Clear();
                    }
                    if (_battle.BanishedItems != null)
                    {
                        for (int k = 0; k < _banished.Count; k++)
                            _battle.BanishedItems.Insert(Math.Min(_banished[k].Key, _battle.BanishedItems.Count), _banished[k].Value);
                        _banished.Clear();
                    }
                    _battle = null;
                }
            }
            catch (Exception e) { Core.Fail("save guard restore", e); }
            return __exception;
        }

        internal static void MergeMeta(MetaSaveData m, int slot)
        {
            if (m == null) return;
            Registry.Ensure();
            Side.Read(slot);
            Registry.GrowSaveArrays();

            int maxBldId = m.NumBuildingsBuilt;
            foreach (var l in Side.Meta)
            {
                var f = Side.Fields(l);
                if (f.Length < 2) continue;
                switch (f[0])
                {
                    case "MC":
                        {
                            int ct = int.Parse(f[1]);
                            if (Content.IsNewChar(ct) && Registry.CharInfoOf(ct) != null)
                            {
                                m.LastChar = (CharType)ct;
                                if (UpgradeMgr.I != null) UpgradeMgr.I.CurChar = Registry.CharInfoOf(ct);
                            }
                            break;
                        }
                    case "MCH":
                        {
                            if (f.Length < 5 || m.Chars == null) break;
                            int ct = int.Parse(f[1]);
                            if (ct >= 0 && ct < m.Chars.Length && m.Chars[ct] != null)
                            {
                                var c = m.Chars[ct];
                                c.IsUnlocked = true;
                                c.Lvl = int.Parse(f[2]);
                                c.CurXP = int.Parse(f[3]);
                                var sp = f[4].Split(',');
                                if (c.BonusStats != null)
                                    for (int i = 0; i < Math.Min(sp.Length, c.BonusStats.Length); i++)
                                        c.BonusStats[i] = int.Parse(sp[i]);
                            }
                            break;
                        }
                    case "MBC":
                        {
                            if (f.Length < 3 || m.BonusChars == null || m.BonusCharAmt == null) break;
                            int ct = int.Parse(f[1]), amt = int.Parse(f[2]);
                            if (Content.IsNewChar(ct))
                            {
                                m.BonusChars.Add((CharType)ct);
                                m.BonusCharAmt.Add(amt);
                            }
                            break;
                        }
                    case "MB":
                        {
                            if (f.Length < 10 || m.Buildings == null) break;
                            int id = int.Parse(f[1]);
                            int type = int.Parse(f[2]);
                            if (Content.BuildingOf(type) == null) break;
                            bool exists = false;
                            for (int i = 0; i < m.Buildings.Count; i++)
                                if (m.Buildings[i] != null && m.Buildings[i].Id == id) { exists = true; break; }
                            if (exists) break;

                            float x = float.Parse(f[3], CultureInfo.InvariantCulture);
                            float y = float.Parse(f[4], CultureInfo.InvariantCulture);
                            var bi = new BuildingInst((BuildingType)type, x, y);
                            bi.Id = id;
                            bi.Rotation = int.Parse(f[5]);
                            bi.UpgradeLvl = int.Parse(f[6]);
                            bi.UpgradePts = int.Parse(f[7]);
                            bi.CurState = (BuildingState)int.Parse(f[8]);
                            var cp = f[9].Split(',');
                            if (bi.ResourcesSpent == null) bi.ResourcesSpent = new Cost();
                            if (bi.ResourcesSpent.Num != null)
                                for (int i = 0; i < Math.Min(cp.Length, bi.ResourcesSpent.Num.Length); i++)
                                    bi.ResourcesSpent.Num[i] = int.Parse(cp[i]);
                            m.Buildings.Add(bi);
                            if (id >= maxBldId) maxBldId = id + 1;
                            break;
                        }
                    case "MFU":
                        {
                            int ut = int.Parse(f[1]);
                            if (Content.IsNewHero(ut)) Gate.Unlocked.Add(ut);
                            break;
                        }
                    case "MBP":
                        {
                            if (f.Length < 3 || m.Blueprints == null) break;
                            int bt = int.Parse(f[1]);
                            if (bt >= Content.BuildingBase && bt < m.Blueprints.Length && m.Blueprints[bt] != null)
                                m.Blueprints[bt].SeenInBuildMenu = f[2] == "1";
                            break;
                        }
                    case "MHS":
                        {
                            if (f.Length < 9 || m.HeroStats == null) break;
                            int ht = int.Parse(f[1]);
                            if (ht >= Content.HeroBase && ht < m.HeroStats.Length && m.HeroStats[ht] != null)
                            {
                                var hs = m.HeroStats[ht];
                                hs.NumObtained = int.Parse(f[2]);
                                // saves from 1.0.0 already own these balls: keep them unlocked
                                if (hs.NumObtained > 0) Gate.Unlocked.Add(ht);
                                hs.NumUpgraded = int.Parse(f[3]);
                                hs.NumNewRejected = int.Parse(f[4]);
                                hs.NumUpgradeRejected = int.Parse(f[5]);
                                hs.NumCompletedRuns = int.Parse(f[6]);
                                hs.TotalLaunches = int.Parse(f[7]);
                                hs.TotalDamage = int.Parse(f[8]);
                            }
                            break;
                        }
                    case "MPS":
                        {
                            if (f.Length < 7 || m.PassiveStats == null) break;
                            int pt = int.Parse(f[1]);
                            if (pt >= Content.PassiveBase && pt < m.PassiveStats.Length && m.PassiveStats[pt] != null)
                            {
                                var ps = m.PassiveStats[pt];
                                ps.NumObtained = int.Parse(f[2]);
                                ps.NumUpgraded = int.Parse(f[3]);
                                ps.NumCompletedRuns = int.Parse(f[4]);
                                ps.NumNewRejected = int.Parse(f[5]);
                                ps.NumUpgradeRejected = int.Parse(f[6]);
                            }
                            break;
                        }
                    case "MLD":     // old format, Ricochet only
                    case "MLC":
                        {
                            bool old = f[0] == "MLD";
                            if (f.Length < (old ? 7 : 8)) break;
                            int ng = int.Parse(f[1]), li = int.Parse(f[2]);
                            int ct = old ? Content.CharBase : int.Parse(f[3]);
                            int o = old ? 3 : 4;
                            LevelData ld = null;
                            if (ng < 0 && m.LvlData != null && li >= 0 && li < m.LvlData.Length) ld = m.LvlData[li];
                            else if (ng >= 0 && m.NGPlusLvlData != null && ng < m.NGPlusLvlData.Count && m.NGPlusLvlData[ng] != null && li >= 0 && li < m.NGPlusLvlData[ng].Length)
                                ld = m.NGPlusLvlData[ng][li];
                            if (ld == null || !Content.IsNewChar(ct)) break;
                            if (ld.BestDifficultyByChar != null && ld.BestDifficultyByChar.Length > ct) ld.BestDifficultyByChar[ct] = int.Parse(f[o]);
                            if (ld.BestTimeByChar != null && ld.BestTimeByChar.Length > ct) ld.BestTimeByChar[ct] = float.Parse(f[o + 1], CultureInfo.InvariantCulture);
                            if (ld.NumAttemptsByChar != null && ld.NumAttemptsByChar.Length > ct) ld.NumAttemptsByChar[ct] = int.Parse(f[o + 2]);
                            if (ld.NumAttemptsBeforeCompletionByChar != null && ld.NumAttemptsBeforeCompletionByChar.Length > ct) ld.NumAttemptsBeforeCompletionByChar[ct] = int.Parse(f[o + 3]);
                            break;
                        }
                }
            }

            if (maxBldId > m.NumBuildingsBuilt) m.NumBuildingsBuilt = maxBldId;
            if (BuildingMgr.I != null && MetaSaveData.I != null && MetaSaveData.I.Pointer == m.Pointer
                && SceneMgr.I != null && SceneMgr.GetCurScene() != GameScene.kMainMenu)
                BuildingMgr.I.CalculateBonuses();
        }

        internal static void MergeBattle(BattleSaveData b)
        {
            if (b == null) return;
            Registry.Ensure();
            Side.Read();
            Registry.GrowSaveArrays();

            foreach (var l in Side.Battle)
            {
                var f = Side.Fields(l);
                if (f.Length < 2) continue;
                switch (f[0])
                {
                    case "BC":
                        {
                            if (b.CurChar == null) break;
                            int ct = int.Parse(f[1]);
                            if (Content.IsNewChar(ct) && Registry.CharInfoOf(ct) != null)
                            {
                                b.CurChar.Type = (CharType)ct;
                                if (UpgradeMgr.I != null) UpgradeMgr.I.CurChar = Registry.CharInfoOf(ct);
                            }
                            if (f.Length >= 3 && f[2] != "-" && b.CurChar.CombinedTypes != null)
                            {
                                foreach (var s in f[2].Split(','))
                                {
                                    int c2 = int.Parse(s);
                                    if (Content.IsNewChar(c2) && !b.CurChar.CombinedTypes.Contains((CharType)c2))
                                        b.CurChar.CombinedTypes.Add((CharType)c2);
                                }
                            }
                            break;
                        }
                    case "BH":
                        {
                            if (f.Length < 4 || b.Heroes == null) break;
                            int idx = int.Parse(f[1]), type = int.Parse(f[2]), lvl = int.Parse(f[3]);
                            if (Content.BallOf(type) == null) break;
                            var hi = new HeroInst((HeroType)type);
                            hi.Lvl = lvl;
                            if (f.Length >= 5 && f[4] != "-" && hi.CombinedHeroes != null)
                                foreach (var s in f[4].Split(',')) hi.CombinedHeroes.Add((HeroType)int.Parse(s));
                            b.Heroes.Insert(Math.Min(idx, b.Heroes.Count), hi);
                            break;
                        }
                    case "BHC":
                        {
                            if (f.Length < 3 || b.Heroes == null) break;
                            int idx = int.Parse(f[1]), modType = int.Parse(f[2]);
                            if (idx >= 0 && idx < b.Heroes.Count && b.Heroes[idx] != null && Content.BallOf(modType) != null)
                            {
                                var ch = b.Heroes[idx].CombinedHeroes;
                                if (ch != null && !ch.Contains((HeroType)modType)) ch.Add((HeroType)modType);
                            }
                            break;
                        }
                    case "BP":
                        {
                            if (f.Length < 4 || b.Passives == null) break;
                            int idx = int.Parse(f[1]), type = int.Parse(f[2]), lvl = int.Parse(f[3]);
                            if (Content.PassiveOf(type) == null) break;
                            var pi = new PassiveInst((PassiveType)type);
                            pi.Lvl = lvl;
                            b.Passives.Insert(Math.Min(idx, b.Passives.Count), pi);
                            break;
                        }
                    case "BB":
                        {
                            if (f.Length < 3 || b.BanishedItems == null || InfoDB.I == null) break;
                            bool isPass = f[1] == "1";
                            int type = int.Parse(f[2]);
                            UpgradeInfo ui = null;
                            if (!isPass && InfoDB.I.Heroes != null && type >= Content.HeroBase && type < InfoDB.I.Heroes.Length && InfoDB.I.Heroes[type] != null)
                                ui = InfoDB.I.Heroes[type].Cast<UpgradeInfo>();
                            else if (isPass && InfoDB.I.Passives != null && type >= Content.PassiveBase && type < InfoDB.I.Passives.Length && InfoDB.I.Passives[type] != null)
                                ui = InfoDB.I.Passives[type].Cast<UpgradeInfo>();
                            if (ui != null && !b.BanishedItems.Contains(ui))
                                b.BanishedItems.Add(ui);
                            break;
                        }
                }
            }

            if (UpgradeMgr.I != null && BattleSaveData.I != null && BattleSaveData.I.Pointer == b.Pointer)
                UpgradeMgr.I.CalculateStats();
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.LoadMetaInSlot))]
    internal static class LoadMetaSlotPatch
    {
        static void Postfix(int slot, MetaSaveData __result)
        {
            try { SaveGuard.MergeMeta(__result ?? MetaSaveData.I, slot); }
            catch (Exception e) { Core.Fail("load meta slot", e); }
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.LoadMeta))]
    internal static class LoadMetaPatch
    {
        static void Postfix(bool __result)
        {
            try { if (__result) SaveGuard.MergeMeta(MetaSaveData.I, Side.Slot()); }
            catch (Exception e) { Core.Fail("load meta", e); }
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.LoadBattleAtPath))]
    internal static class LoadBattlePathPatch
    {
        static void Postfix(BattleSaveData __result)
        {
            try { if (__result != null) SaveGuard.MergeBattle(__result); }
            catch (Exception e) { Core.Fail("load battle path", e); }
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.LoadBattle))]
    internal static class LoadBattlePatch
    {
        static void Postfix(bool __result)
        {
            try { if (__result && BattleSaveData.I != null) SaveGuard.MergeBattle(BattleSaveData.I); }
            catch (Exception e) { Core.Fail("load battle", e); }
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.ClearBattle))]
    internal static class ClearBattlePatch
    {
        static void Postfix()
        {
            try { foreach (var r in Content.ResetHandlers) { try { r(); } catch (Exception re) { Core.Fail("reset", re); } } Side.ClearBattle(); }
            catch (Exception e) { Core.Fail("clear battle", e); }
        }
    }

    [HarmonyPatch(typeof(SaveMgr), nameof(SaveMgr.StartNewBattle))]
    internal static class NewBattlePatch
    {
        static void Postfix()
        {
            try { foreach (var r in Content.ResetHandlers) { try { r(); } catch (Exception re) { Core.Fail("reset", re); } } Side.ClearBattle(); }
            catch (Exception e) { Core.Fail("new battle", e); }
        }
    }
}
