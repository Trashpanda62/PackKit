using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace PackKit
{
    /// UpgradeChoice is a value type in the game. Writing one through the interop list wrapper stores garbage (the boxed header bytes),
    /// so choices are written straight into the list's backing array, field by field, at the offsets the game itself uses.
    internal static class ChoiceRaw
    {
        static bool _init, _ok;
        static int _stride, _oType, _oEq, _oEvo, _oInfo, _oNew;

        static int Off(string name)
        {
            var f = typeof(UpgradeChoice).GetField("NativeFieldInfoPtr_" + name, BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            if (f == null) throw new Exception("no field ptr " + name);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null)) - 16; // unboxed struct: boxed offset minus object header
        }

        static void Init()
        {
            if (_init) return;
            _init = true;
            try
            {
                uint align = 0;
                _stride = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<UpgradeChoice>.NativeClassPtr, ref align);
                _oType = Off("Type");
                _oEq = Off("EquipmentIdx");
                _oEvo = Off("EvoIdx");
                _oInfo = Off("Info");
                _oNew = Off("IsNew");
                _ok = _stride > 0 && _stride < 256;
            }
            catch (Exception e) { Core.L.LogError("ChoiceRaw init: " + e.Message); _ok = false; }
        }

        static IntPtr Elem(Il2CppSystem.Collections.Generic.List<UpgradeChoice> list, int i, out IntPtr itemsArr)
        {
            itemsArr = Marshal.ReadIntPtr(list.Pointer + 0x10); // List<T>._items
            int size = Marshal.ReadInt32(list.Pointer + 0x18);  // List<T>._size
            if (itemsArr == IntPtr.Zero || i < 0 || i >= size) return IntPtr.Zero;
            return itemsArr + 0x20 + i * _stride;               // il2cpp array data starts at +0x20
        }

        /// Replace element i in list.
        internal static bool Set(Il2CppSystem.Collections.Generic.List<UpgradeChoice> list, int i, UpgradeType type, int eqIdx, UpgradeInfo info, bool isNew, int evoIdx = 0)
        {
            Init();
            if (!_ok || list == null || info == null) return false;
            IntPtr arr;
            var p = Elem(list, i, out arr);
            if (p == IntPtr.Zero) return false;
            Marshal.WriteInt32(p + _oType, (int)type);
            Marshal.WriteInt32(p + _oEq, eqIdx);
            Marshal.WriteInt32(p + _oEvo, evoIdx);
            IL2CPP.il2cpp_gc_wbarrier_set_field(arr, p + _oInfo, info.Pointer);
            Marshal.WriteByte(p + _oNew, (byte)(isNew ? 1 : 0));
            return true;
        }

        /// Append a new UpgradeChoice directly to the native List<UpgradeChoice> backing array, growing capacity if needed.
        internal static bool Add(Il2CppSystem.Collections.Generic.List<UpgradeChoice> list, UpgradeType type, int eqIdx, UpgradeInfo info, bool isNew, int evoIdx = 0)
        {
            Init();
            if (!_ok || list == null || info == null) return false;
            IntPtr items = Marshal.ReadIntPtr(list.Pointer + 0x10);
            int size = Marshal.ReadInt32(list.Pointer + 0x18);
            int cap = items != IntPtr.Zero ? (int)Marshal.ReadInt64(items + 0x18) : 0;
            if (items == IntPtr.Zero || size >= cap)
            {
                int newCap = Math.Max(4, cap * 2);
                IntPtr newArr = IL2CPP.il2cpp_array_new(Il2CppClassPointerStore<UpgradeChoice>.NativeClassPtr, (ulong)newCap);
                if (newArr == IntPtr.Zero) return false;
                if (items != IntPtr.Zero && size > 0)
                {
                    int bytes = size * _stride;
                    for (int b = 0; b < bytes; b++) Marshal.WriteByte(newArr + 0x20 + b, Marshal.ReadByte(items + 0x20 + b));
                    for (int k = 0; k < size; k++)
                    {
                        IntPtr refPtr = Marshal.ReadIntPtr(newArr + 0x20 + k * _stride + _oInfo);
                        if (refPtr != IntPtr.Zero) IL2CPP.il2cpp_gc_wbarrier_set_field(newArr, newArr + 0x20 + k * _stride + _oInfo, refPtr);
                    }
                }
                IL2CPP.il2cpp_gc_wbarrier_set_field(list.Pointer, list.Pointer + 0x10, newArr);
                items = newArr;
            }
            Marshal.WriteInt32(list.Pointer + 0x18, size + 1);
            Marshal.WriteInt32(list.Pointer + 0x1C, Marshal.ReadInt32(list.Pointer + 0x1C) + 1);
            return Set(list, size, type, eqIdx, info, isNew, evoIdx);
        }
    }
}
