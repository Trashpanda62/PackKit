using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using UnityEngine;

namespace PackKit
{
    /// key -> id, persisted in PackKit\PackIds.json. An id is never reused and never changes.
    /// The legacy table pins the Expansion Pack 1.0 and 1.1 ids so old saves keep working.
    internal static class KeyMap
    {
        internal static readonly string[] Kinds = { "ball", "passive", "char", "building" };
        /// Game kNum bases (vanilla array lengths).
        internal static readonly int[] Bases = { 114, 117, 31, 125 };

        /// Legacy Expansion Pack ids: index = id - base.
        static readonly string[][] Legacy =
        {
            new[] { "frostvenom", "magnet", "echo", "emberseed", "siphon", "runeball", "hoarfrost", "wildfire", "bloodrune", "stormcoil", "mirage" },
            new[] { "clover", "quill", "greaves", "quiver", "whetstone", "pouch", "holster", "weights", "tonic", "hearthstone", "dice", "watch", "sparkplug", "vial", "thistle", "mitt" },
            new[] { "ricochet" },
            new[] { "lookout", "tinker", "vault", "dummy" },
        };
        internal const string LegacyNs = "bxp.expansionpack";

        internal static readonly Dictionary<string, int>[] Ids =
            { new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>() };

        internal static int KindIndex(string kind) { return Array.IndexOf(Kinds, kind); }
        internal static string Full(string ns, string kind, string key) { return ns + "." + kind + "." + key; }

        static string PathMap() { return Path.Combine(Path.Combine(Application.persistentDataPath, "PackKit"), "PackIds.json"); }

        internal static void Load(ManualLogSource log)
        {
            for (int k = 0; k < 4; k++)
            {
                Ids[k].Clear();
                for (int i = 0; i < Legacy[k].Length; i++) Ids[k][Full(LegacyNs, Kinds[k], Legacy[k][i])] = Bases[k] + i;
            }
            bool loaded = TryRead(PathMap(), log) || TryRead(PathMap() + ".bak", log);
            if (!loaded) RecoverFromSideFiles(log);
        }

        static bool TryRead(string p, ManualLogSource log)
        {
            try
            {
                if (!File.Exists(p)) return false;
                foreach (var line in File.ReadAllLines(p))
                {
                    var f = line.Split(' ');
                    if (f.Length != 3) continue;
                    int k = KindIndex(f[0]);
                    int id;
                    if (k < 0 || !int.TryParse(f[1], out id) || id < Bases[k]) continue;
                    int old;
                    if (Ids[k].TryGetValue(f[2], out old) && old != id) { log.LogWarning("PackKit id map: key " + f[2] + " keeps its legacy id " + old); continue; }
                    Ids[k][f[2]] = id;
                }
                return true;
            }
            catch (Exception e) { log.LogWarning("PackKit id map read: " + e.Message); return false; }
        }

        /// Map file lost: rebuild from MKEY lines in side files (each side file lists the key of every id it stores).
        static void RecoverFromSideFiles(ManualLogSource log)
        {
            try
            {
                var dir = Path.Combine(Application.persistentDataPath, "PackKit");
                if (!Directory.Exists(dir)) return;
                int n = 0;
                foreach (var file in Directory.GetFiles(dir, "Packs_slot*.txt"))
                    foreach (var line in File.ReadAllLines(file))
                    {
                        if (!line.StartsWith("MKEY ")) continue;
                        var f = line.Split(' ');
                        int k = f.Length == 4 ? KindIndex(f[1]) : -1;
                        int id;
                        if (k < 0 || !int.TryParse(f[2], out id) || id < Bases[k] || Ids[k].ContainsKey(f[3])) continue;
                        bool taken = false;
                        foreach (var v in Ids[k].Values) if (v == id) taken = true;
                        if (taken) continue;
                        Ids[k][f[3]] = id; n++;
                    }
                if (n > 0) log.LogInfo("PackKit id map rebuilt from side files: " + n + " keys");
            }
            catch (Exception e) { log.LogWarning("PackKit id map recovery: " + e.Message); }
        }

        /// Gives every present key an id (existing id kept; new keys in sorted order above everything reserved) and saves the map.
        internal static void Allocate(List<string>[] present, ManualLogSource log)
        {
            bool changed = false;
            for (int k = 0; k < 4; k++)
            {
                int next = Bases[k];
                foreach (var v in Ids[k].Values) if (v >= next) next = v + 1;
                present[k].Sort(StringComparer.Ordinal);
                foreach (var key in present[k])
                {
                    if (Ids[k].ContainsKey(key)) continue;
                    Ids[k][key] = next++;
                    changed = true;
                }
            }
            if (changed || !File.Exists(PathMap())) Save(log);
        }

        internal static void Save(ManualLogSource log)
        {
            try
            {
                var p = PathMap();
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                var sb = new StringBuilder();
                for (int k = 0; k < 4; k++)
                {
                    var l = new List<KeyValuePair<string, int>>(Ids[k]);
                    l.Sort((a, b) => a.Value.CompareTo(b.Value));
                    foreach (var kv in l) sb.Append(Kinds[k]).Append(' ').Append(kv.Value).Append(' ').Append(kv.Key).Append('\n');
                }
                var tmp = p + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(p)) { File.Copy(p, p + ".bak", true); File.Delete(p); }
                File.Move(tmp, p);
            }
            catch (Exception e) { log.LogWarning("PackKit id map write: " + e.Message); }
        }

        internal static int Get(string kind, string fullKey)
        {
            int k = KindIndex(kind), id;
            return k >= 0 && Ids[k].TryGetValue(fullKey, out id) ? id : -1;
        }
    }
}
