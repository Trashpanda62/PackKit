using System;

namespace PackKit
{
    /// Helpers for the passives the current run holds (BattleSaveData.I.Passives).
    internal static class Held
    {
        /// Level (0 to 2) of the held passive with this full key, or -1 when not held.
        internal static int Level(string fullKey)
        {
            int id = Content.ResolvePassive(fullKey);
            if (id < 0) id = Content.ResolvePassiveAny(fullKey);
            var b = BattleSaveData.I;
            if (id < 0 || b == null || b.Passives == null) return -1;
            int best = -1;
            for (int i = 0; i < b.Passives.Count; i++)
            {
                var p = b.Passives[i];
                if (p != null && (int)p.Type == id && p.Lvl > best) best = p.Lvl;
            }
            return best;
        }

        /// How many different passives of one pack (namespace, for example "acme.mypack") the run holds.
        internal static int CountOfPack(string ns)
        {
            var b = BattleSaveData.I;
            if (b == null || b.Passives == null) return 0;
            int n = 0;
            for (int i = 0; i < b.Passives.Count; i++)
            {
                var p = b.Passives[i];
                if (p == null) continue;
                var d = Content.PassiveOf((int)p.Type);
                if (d != null && !d.Filler && d.Pack == ns) n++;
            }
            return n;
        }

        /// Gives the run a passive (or raises it to at least lvl) and recalculates stats. False when the key is unknown or no run is active.
        internal static bool Grant(string fullKey, int lvl)
        {
            int id = Content.ResolvePassive(fullKey);
            var b = BattleSaveData.I;
            if (id < 0 || b == null || b.Passives == null) return false;
            for (int i = 0; i < b.Passives.Count; i++)
            {
                var p = b.Passives[i];
                if (p != null && (int)p.Type == id) { if (p.Lvl < lvl) p.Lvl = lvl; if (UpgradeMgr.I != null) UpgradeMgr.I.CalculateStats(); return true; }
            }
            var np = new PassiveInst((PassiveType)id); np.Lvl = lvl;
            b.Passives.Add(np);
            if (UpgradeMgr.I != null) UpgradeMgr.I.CalculateStats();
            return true;
        }
    }
}
