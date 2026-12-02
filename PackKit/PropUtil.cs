namespace PackKit
{
    /// Helpers for pack ball definitions.
    internal static class PropUtil
    {
        /// Copies one property from the clone source when it has it, else sets the fallback (int.MinValue = leave unset).
        internal static void Copy(HeroInfo from, Il2CppSystem.Collections.Generic.Dictionary<PropertyType, int> dst, PropertyType pt, int fallback)
        {
            if (from != null && from.Properties != null && from.Properties.ContainsKey(pt))
                dst[pt] = from.Properties[pt];
            else if (fallback != int.MinValue)
                dst[pt] = fallback;
        }

        internal static HeroInfo Vanilla(HeroType t) { return InfoDB.I.Heroes[(int)t]; }
    }
}
