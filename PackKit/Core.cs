using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PackKit
{
    /// Pack registration, cross-DLL rendezvous, election and host start-up.
    /// Every pack DLL carries a copy of this code. Only one copy (the host) runs the shared systems; the others only hand over their content.
    internal static class Core
    {
        internal const int Major = 1, Minor = 0, Patch = 1;
        internal const int ApiLevel = 1;
        internal static string CoreVersion { get { return Major + "." + Minor + "." + Patch; } }

        internal static ManualLogSource L;
        internal static bool IsHost;
        internal static string PluginId, Ns, PackName, PackVersion;
        internal static int MinApi = 1;

        static int _fails;
        internal static void Fail(string where, Exception e) { if (_fails++ < 3 && L != null) L.LogError("PackKit " + where + ": " + e); }

        // Content handed over by this DLL's pack.
        static readonly List<object> _passives = new List<object>(), _balls = new List<object>(), _buildings = new List<object>(), _chars = new List<object>(), _pairs = new List<object>();
        static Action<UpgradeMgr> _calc;
        static Action _reset;
        static ConcurrentDictionary<string, object> _slot;
        static bool _joined;

        // Host-side configuration (packkit.cfg).
        internal static ConfigFile Cfg;
        internal static ConfigEntry<bool> CfgGate;
        internal static ConfigEntry<float> CfgShare;
        internal static ConfigEntry<int> CfgMaxCards;

        // ---- pack API ----
        internal static void Begin(BasePlugin plugin, string ns, string name, string version, int minApi = 1)
        {
            L = plugin.Log; PluginId = MetadataId(plugin); Ns = ns; PackName = name; PackVersion = version; MinApi = minApi;
        }
        static string MetadataId(BasePlugin p) { var a = p.GetType().GetCustomAttribute<BepInPlugin>(); return a != null ? a.GUID : p.GetType().FullName; }

        internal static void Add(PassiveDef d)
        {
            if (!Valid("passive", d == null ? null : d.Key, d == null ? null : d.Name)) return;
            d.Lvl = Pad3(d.Lvl, d.Name);
            d.Pack = Ns; d.Asm = typeof(Core).Assembly; _passives.Add(d);
        }
        internal static void Add(BallDef d)
        {
            if (!Valid("ball", d == null ? null : d.Key, d == null ? null : d.Name)) return;
            d.Lvl = Pad3(d.Lvl, d.Name);
            d.Pack = Ns; d.Asm = typeof(Core).Assembly; _balls.Add(d);
        }
        internal static void Add(BuildingDef d)
        {
            if (!Valid("building", d == null ? null : d.Key, d == null ? null : d.Name)) return;
            if (d.BonusByLvl == null || d.BonusByLvl.Length < 3) d.BonusByLvl = new[] { 1, 2, 3 };
            d.Pack = Ns; d.Asm = typeof(Core).Assembly; _buildings.Add(d);
        }
        internal static void Add(CharDef d)
        {
            if (!Valid("character", d == null ? null : d.Key, d == null ? null : d.Name)) return;
            d.Pack = Ns; d.Asm = typeof(Core).Assembly; _chars.Add(d);
        }
        static bool Valid(string kind, string key, string name)
        {
            bool ok = !string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(name);
            if (ok) foreach (var c in key) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.')) ok = false;
            if (!ok && L != null) L.LogError("PackKit: " + PackName + " tried to add a " + kind + " with a missing name or a bad key ('" + key + "', keys use a-z 0-9 and dots only). It is skipped.");
            return ok;
        }
        static string[] Pad3(string[] lv, string name)
        {
            var r = new string[3];
            for (int i = 0; i < 3; i++) r[i] = lv != null && lv.Length > 0 ? (lv[Math.Min(i, lv.Length - 1)] ?? name) : name;
            return r;
        }
        internal static void Add(PairDef d) { _pairs.Add(d); }
        /// Declares an older release of this pack that PackKit must migrate from: its plugin id, the data folder under the game profile,
        /// the prefix of its per-slot side file (files are named <prefix>_slot<N>.txt), its old config file name and the first version that runs on PackKit (e.g. 1.2).
        internal static void Legacy(string oldPluginId, string dataFolder, string sidePrefix, string oldCfgFile, int minMajor, int minMinor)
        { _legacy.Add(new object[] { oldPluginId, dataFolder, sidePrefix, oldCfgFile, minMajor, minMinor }); }
        static readonly List<object[]> _legacy = new List<object[]>();
        /// All legacy descriptors from every pack (host side).
        internal static readonly List<object[]> Legacies = new List<object[]>();

        internal static void OnCalcStats(Action<UpgradeMgr> h) { _calc += h; }
        internal static void OnBattleReset(Action h) { _reset += h; }

        /// True while this pack is registered with the host (false if the host was too old or the pack was refused).
        internal static bool PackActive(string ns) { return _slot != null && _slot.ContainsKey("active:" + ns); }

        /// Call once at the end of Load(), after all Add calls.
        internal static void End()
        {
            if (_joined) return;
            _joined = true;
            const string name = "packkit.bridge.v1";
            var fresh = new ConcurrentDictionary<string, object>();
            var cur = AppDomain.CurrentDomain.GetData(name) as ConcurrentDictionary<string, object>;
            if (cur == null) { AppDomain.CurrentDomain.SetData(name, fresh); cur = AppDomain.CurrentDomain.GetData(name) as ConcurrentDictionary<string, object>; }
            _slot = cur;
            int idx;
            lock (_slot) { object o; int n = _slot.TryGetValue("count", out o) ? (int)o : 0; idx = ++n; _slot["count"] = n; }
            var offer = new Dictionary<string, object>
            {
                ["id"] = PluginId, ["ns"] = Ns, ["name"] = PackName, ["ver"] = PackVersion,
                ["core"] = new[] { Major, Minor, Patch }, ["api"] = ApiLevel, ["minApi"] = MinApi, ["idx"] = idx,
                ["passives"] = _passives.ToArray(), ["balls"] = _balls.ToArray(), ["buildings"] = _buildings.ToArray(), ["chars"] = _chars.ToArray(),
                ["pairs"] = _pairs.ToArray(), ["legacy"] = _legacy.ToArray(), ["calc"] = _calc, ["reset"] = _reset,
                ["host"] = new Action(RunHost),
                ["sync"] = new Action<Dictionary<string, object>>(SyncGuest),
            };
            lock (_slot)
            {
                object lo; List<Dictionary<string, object>> list;
                if (_slot.TryGetValue("offers", out lo)) list = (List<Dictionary<string, object>>)lo; else { list = new List<Dictionary<string, object>>(); _slot["offers"] = list; }
                list.Add(offer);
            }
            L.LogInfo("PackKit " + CoreVersion + ": " + PackName + " " + PackVersion + " joined (load " + idx + ", " + _balls.Count + " balls, " + _passives.Count + " passives, "
                + _chars.Count + " characters, " + _buildings.Count + " buildings).");
            try
            {
                var h = new Harmony("packkit.trigger." + PluginId);
                h.Patch(AccessTools.Method(typeof(InfoDB), "Awake"), postfix: new HarmonyMethod(typeof(Core), nameof(TriggerPost)));
            }
            catch (Exception e) { L.LogError("PackKit trigger patch failed: " + e.Message); }
        }

        static void TriggerPost() { try { Trigger(); } catch (Exception e) { Fail("trigger", e); } }

        /// Runs the election once (first caller wins the right to run it) and starts the host.
        internal static void Trigger()
        {
            if (_slot == null) return;
            Action host = null;
            lock (_slot)
            {
                if (_slot.ContainsKey("frozen")) return;
                _slot["frozen"] = true;
                var offers = (List<Dictionary<string, object>>)_slot["offers"];
                Dictionary<string, object> best = null;
                foreach (var o in offers)
                    if (best == null || Newer(o, best)) best = o;
                _slot["winner"] = best["id"];
                host = (Action)best["host"];
                L.LogInfo("PackKit election: " + offers.Count + " pack(s), host = " + best["id"] + " (core " + Ver(best) + ")");
            }
            host();
        }

        static string Ver(Dictionary<string, object> o) { var c = (int[])o["core"]; return c[0] + "." + c[1] + "." + c[2]; }

        static bool Newer(Dictionary<string, object> a, Dictionary<string, object> b)
        {
            var ca = (int[])a["core"]; var cb = (int[])b["core"];
            for (int i = 0; i < 3; i++) if (ca[i] != cb[i]) return ca[i] > cb[i];
            return (int)a["idx"] < (int)b["idx"];
        }

        /// Called inside the winning DLL only.
        static void RunHost()
        {
            IsHost = true;
            try
            {
                var offers = (List<Dictionary<string, object>>)_slot["offers"];
                Legacies.Clear();
                foreach (var o in offers) { var lg = o["legacy"] as object[]; if (lg != null) foreach (var x in lg) Legacies.Add((object[])x); }
                BindConfig();
                var accepted = new List<Dictionary<string, object>>();
                string oldPack = OldPackPresent();
                foreach (var o in offers)
                {
                    string ns = (string)o["ns"], id = (string)o["id"];
                    if ((int)o["minApi"] > ApiLevel) { L.LogWarning("PackKit: " + o["name"] + " needs a newer PackKit (API " + o["minApi"] + "). Update that pack. It is switched off."); continue; }
                    if (oldPack != null && ns != KeyMap.LegacyNs)
                    { L.LogWarning("PackKit: an older " + oldPack + " is installed. Update it. " + o["name"] + " is switched off."); continue; }
                    accepted.Add(o);
                }
                if (oldPack != null)
                {
                    L.LogWarning("PackKit: an older " + oldPack + " is present. No new content is registered this launch.");
                    return;
                }
                Content.ActivePacks.Clear();
                BuildContent(accepted);
                foreach (var o in accepted) { _slot["active:" + (string)o["ns"]] = true; Content.ActivePacks.Add((string)o["ns"]); }
                Publish(offers);
                InstallHostPatches();
                Registry.Ensure();
            }
            catch (Exception e) { Fail("host start", e); }
        }

        /// Hands the merged tables and id map to every other DLL, so its Content, KeyMap and Held lookups work when it is not the host.
        /// Older copies have no "sync" entry and are skipped.
        static void Publish(List<Dictionary<string, object>> offers)
        {
            var pub = new Dictionary<string, object>
            {
                ["balls"] = AsObjects(Content.Balls), ["passives"] = AsObjects(Content.Passives), ["chars"] = AsObjects(Content.Chars), ["buildings"] = AsObjects(Content.Buildings),
                ["ids"] = KeyMap.Ids, ["active"] = new List<string>(Content.ActivePacks).ToArray(), ["totals"] = Content.BuildingTotals,
            };
            foreach (var o in offers)
            {
                object s;
                if ((string)o["id"] == PluginId || !o.TryGetValue("sync", out s)) continue;
                try { ((Action<Dictionary<string, object>>)s)(pub); }
                catch (Exception e) { L.LogError("PackKit: could not share tables with " + o["name"] + ": " + e.Message); }
            }
        }

        static object[] AsObjects<T>(T[] a) where T : class { var r = new object[a.Length]; Array.Copy(a, r, a.Length); return r; }

        /// Runs inside a guest DLL.
        static void SyncGuest(Dictionary<string, object> pub)
        {
            Content.Balls = Bag.CopyAll<BallDef>((object[])pub["balls"]);
            Content.Passives = Bag.CopyAll<PassiveDef>((object[])pub["passives"]);
            Content.Chars = Bag.CopyAll<CharDef>((object[])pub["chars"]);
            Content.Buildings = Bag.CopyAll<BuildingDef>((object[])pub["buildings"]);
            var ids = (Dictionary<string, int>[])pub["ids"];
            for (int k = 0; k < ids.Length && k < KeyMap.Ids.Length; k++)
            {
                KeyMap.Ids[k].Clear();
                foreach (var kv in ids[k]) KeyMap.Ids[k][kv.Key] = kv.Value;
            }
            Content.ActivePacks.Clear();
            foreach (var ns in (string[])pub["active"]) Content.ActivePacks.Add(ns);
            Content.BuildingTotals = (Dictionary<int, int>)pub["totals"];
        }

        /// Name of an installed pack that is older than the first PackKit release of that pack, or null.
        static string OldPackPresent()
        {
            try
            {
                var ch = IL2CPPChainloader.Instance;
                if (ch == null) return null;
                foreach (var lg in Legacies)
                    foreach (var kv in ch.Plugins)
                    {
                        if (kv.Key != (string)lg[0]) continue;
                        object meta = kv.Value.Metadata;
                        object ver = meta.GetType().GetProperty("Version").GetValue(meta);
                        var parts = ver.ToString().Split('.', '-', '+');
                        int major = int.Parse(parts[0]), minor = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                        if (major < (int)lg[4] || (major == (int)lg[4] && minor < (int)lg[5])) return (string)lg[0];
                    }
            }
            catch { }
            return null;
        }

        static void BindConfig()
        {
            var path = System.IO.Path.Combine(Paths.ConfigPath, "packkit.cfg");
            bool fresh = !System.IO.File.Exists(path);
            Cfg = new ConfigFile(path, true);
            bool gateOld = true; float shareOld = 0.5f;
            if (fresh)
            {
                // Import the two Expansion Pack 1.1 settings once.
                try
                {
                    foreach (var lg in Legacies)
                    {
                        if (string.IsNullOrEmpty((string)lg[3])) continue;
                        var oldPath = System.IO.Path.Combine(Paths.ConfigPath, (string)lg[3]);
                        if (!System.IO.File.Exists(oldPath)) continue;
                        var oc = new ConfigFile(oldPath, false);
                        var g = oc.Bind("LevelUp", "RequireUnlockAndParts", true, "x");
                        var sh = oc.Bind("LevelUp", "RecipeShare", 0.5f, "x");
                        gateOld = g.Value; shareOld = sh.Value;
                        break;
                    }
                }
                catch { }
            }
            CfgGate = Cfg.Bind("LevelUp", "RequireUnlockAndParts", gateOld,
                "New fusion balls only appear as level-up cards after you have made them once on the evolution screen (kept per save slot) AND you hold enough of the parts of one of their recipes. Set to false to offer them freely.");
            CfgShare = Cfg.Bind("LevelUp", "RecipeShare", shareOld,
                new ConfigDescription("Share of a ball's recipes you must hold parts for before it can appear on level-up cards. 0.5 = half, rounded up. Making a ball on the evolution screen always works.",
                    new AcceptableValueRange<float>(0f, 1f)));
            CfgMaxCards = Cfg.Bind("LevelUp", "MaxPackCards", 2,
                new ConfigDescription("Most cards per level-up that may come from packs (all packs together). With several packs installed each pack gets at most one of them.",
                    new AcceptableValueRange<int>(1, 4)));
        }

        static void BuildContent(List<Dictionary<string, object>> accepted)
        {
            KeyMap.Load(L);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var present = new List<string>[] { new List<string>(), new List<string>(), new List<string>(), new List<string>() };
            var balls = new List<BallDef>(); var passives = new List<PassiveDef>(); var chars = new List<CharDef>(); var blds = new List<BuildingDef>();
            foreach (var o in accepted)
            {
                string ns = (string)o["ns"];
                foreach (var d in Bag.CopyAll<BallDef>((object[])o["balls"])) Take(d, d.Key, ns, "ball", d.Pack, seen, present[0], balls);
                foreach (var d in Bag.CopyAll<PassiveDef>((object[])o["passives"])) Take(d, d.Key, ns, "passive", d.Pack, seen, present[1], passives);
                foreach (var d in Bag.CopyAll<CharDef>((object[])o["chars"])) Take(d, d.Key, ns, "char", d.Pack, seen, present[2], chars);
                foreach (var d in Bag.CopyAll<BuildingDef>((object[])o["buildings"])) Take(d, d.Key, ns, "building", d.Pack, seen, present[3], blds);
                foreach (var p in Bag.CopyAll<PairDef>((object[])o["pairs"])) Content.Pairs.Add(p);
                var calc = o["calc"] as Action<UpgradeMgr>;
                if (calc != null) Content.CalcHandlers.Add(calc);
                var rst = o["reset"] as Action;
                if (rst != null) Content.ResetHandlers.Add(rst);
            }
            KeyMap.Allocate(present, L);

            Content.Balls = Place(balls, 0, d => d.Type, (d, t) => d.Type = t, t => new BallDef { Filler = true, Pack = KeyMap.LegacyNs, Key = "filler" + t, Name = "Unused", CloneFrom = (int)HeroType.kFreeze, Lvl = new[] { "Unused" }, HitEffects = new StatusEffectType[0], Type = t });
            Content.Passives = Place(passives, 1, d => d.Type, (d, t) => d.Type = t, t => new PassiveDef { Filler = true, Pack = KeyMap.LegacyNs, Key = "filler" + t, Name = "Unused", CloneFrom = 11, Lvl = new[] { "Unused", "Unused", "Unused" }, Type = t });
            Content.Chars = Place(chars, 2, d => d.Type, (d, t) => d.Type = t, t => new CharDef { Filler = true, Pack = KeyMap.LegacyNs, Key = "filler" + t, Name = "Unused", Type = t });
            Content.Buildings = Place(blds, 3, d => d.Type, (d, t) => d.Type = t, t => new BuildingDef { Filler = true, Pack = KeyMap.LegacyNs, Key = "filler" + t, Name = "Unused", CloneFrom = (int)BuildingType.kSchoolhouse, BonusByLvl = new[] { 0, 0, 0 }, Desc = "Unused", Type = t });
            L.LogInfo("PackKit content: " + Content.Balls.Length + " ball ids, " + Content.Passives.Length + " passive ids, " + Content.Chars.Length + " character ids, " + Content.Buildings.Length + " building ids.");
        }

        static void Take<T>(T d, string key, string ns, string kind, string pack, HashSet<string> seen, List<string> present, List<T> list)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(pack)) return;
            string full = KeyMap.Full(pack, kind, key);
            if (!seen.Add(full)) { L.LogWarning("PackKit: duplicate key " + full + " refused."); return; }
            present.Add(full);
            list.Add(d);
        }

        static T[] Place<T>(List<T> defs, int kind, Func<T, int> getType, Action<T, int> setType, Func<int, T> filler) where T : class
        {
            var byId = new SortedDictionary<int, T>();
            foreach (var d in defs)
            {
                string full = KeyMap.Full(PackOf(d), KeyMap.Kinds[kind], KeyOf(d));
                int id = KeyMap.Get(KeyMap.Kinds[kind], full);
                if (id < 0) continue;
                setType(d, id);
                byId[id] = d;
            }
            int max = KeyMap.Bases[kind] - 1;
            foreach (var k in byId.Keys) if (k > max) max = k;
            var arr = new T[max - KeyMap.Bases[kind] + 1];
            for (int i = 0; i < arr.Length; i++)
            {
                T d;
                arr[i] = byId.TryGetValue(KeyMap.Bases[kind] + i, out d) ? d : filler(KeyMap.Bases[kind] + i);
            }
            return arr;
        }

        static string PackOf(object d) { return (string)d.GetType().GetField("Pack").GetValue(d); }
        static string KeyOf(object d) { return (string)d.GetType().GetField("Key").GetValue(d); }

        static void InstallHostPatches()
        {
            var h = new Harmony("packkit.host." + PluginId);
            int n = 0;
            foreach (var t in typeof(Core).Assembly.GetTypes())
            {
                if (t.Namespace != "PackKit") continue;
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { h.CreateClassProcessor(t).Patch(); n++; }
                catch (Exception e) { L.LogError("PackKit patch " + t.Name + ": " + e.Message); }
            }
            try { SaveGuard.Install(h); } catch (Exception e) { L.LogError("PackKit SaveGuard: " + e.Message); }
            L.LogInfo("PackKit host: " + n + " shared patches installed.");
        }

        /// Per frame, from each DLL's own runner. Only the host works; the others do nothing.
        internal static void Tick()
        {
            if (_slot == null) return;
            try
            {
                if (!_slot.ContainsKey("frozen") && InfoDB.I != null) Trigger();   // fallback if the Awake hook was missed
                if (!IsHost) return;
                Registry.Ensure();
                Registry.GrowSaveArrays();
                Cheat.Mark(BattleSaveData.I);
            }
            catch (Exception e) { Fail("tick", e); }
        }
    }
}
