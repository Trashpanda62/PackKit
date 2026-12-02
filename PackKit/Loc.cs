using System;
using I2.Loc;

namespace PackKit
{
    /// Adds "Generated/<slug>_name|_desc|_lvlN" terms to the game's own I2 source, in every language, in English.
    internal static class Loc
    {
        internal static void Set(string term, string text)
        {
            try
            {
                var src = InfoDB.I.Loc.SourceData;
                var td = src.GetTermData(term, false);
                if (td == null) td = src.AddTerm(term);
                if (td == null) return;
                int n = src.mLanguages.Count;
                if (td.Languages == null || td.Languages.Length < n) td.Languages = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(n);
                for (int i = 0; i < n; i++) td.Languages[i] = text;
            }
            catch (Exception e) { Core.L.LogWarning("loc " + term + ": " + e.Message); }
        }
    }
}
