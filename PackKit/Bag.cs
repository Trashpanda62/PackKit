using System;
using System.Reflection;

namespace PackKit
{
    /// Copies a definition object from another DLL into this DLL's own type by public field name.
    /// Unknown fields are ignored (newer pack with older core); missing fields keep defaults (older pack with newer core).
    internal static class Bag
    {
        internal static T Copy<T>(object src) where T : new()
        {
            var dst = new T();
            if (src == null) return dst;
            var dt = typeof(T);
            foreach (var f in src.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var df = dt.GetField(f.Name, BindingFlags.Public | BindingFlags.Instance);
                if (df == null || !df.FieldType.IsAssignableFrom(f.FieldType)) continue;
                try { df.SetValue(dst, f.GetValue(src)); } catch { }
            }
            return dst;
        }

        internal static T[] CopyAll<T>(object[] src) where T : new()
        {
            if (src == null) return new T[0];
            var r = new T[src.Length];
            for (int i = 0; i < src.Length; i++) r[i] = Copy<T>(src[i]);
            return r;
        }
    }
}
