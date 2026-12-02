using System;

namespace PackKit
{
    internal static class Cheat
    {
        static IntPtr _logged;

        /// Runs that use pack content are marked cheated (BattleSaveData.Cheated), so they stay off vanilla leaderboards.
        internal static void Mark(BattleSaveData bsd)
        {
            if (bsd == null || Content.ActivePacks.Count == 0) return;
            if (!bsd.Cheated) bsd.Cheated = true;
            if (_logged != bsd.Pointer)
            {
                _logged = bsd.Pointer;
                Core.L.LogInfo("PackKit: packs are active (" + string.Join(", ", Content.ActivePacks) + "), so this run is marked as cheated (BattleSaveData.Cheated = " + bsd.Cheated + ").");
            }
        }
    }
}
