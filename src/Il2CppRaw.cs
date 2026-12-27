using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;

namespace GearBlocksMultiplayer
{
    /// <summary>
    /// Direct reads of the game's collections. Interop enumerators over generic structs are slow and not always
    /// available in an ahead-of-time compiled game, and constructions can hold thousands of parts.
    /// </summary>
    internal static unsafe class Raw
    {
        private const int ArrayLength = 0x18, ArrayData = 0x20;
        private static readonly Dictionary<(IntPtr, string), int> _offsets = new Dictionary<(IntPtr, string), int>();

        public static int Offset(IntPtr klass, string name)
        {
            var key = (klass, name);
            if (_offsets.TryGetValue(key, out int off)) return off;
            for (var k = klass; k != IntPtr.Zero; k = IL2CPP.il2cpp_class_get_parent(k))
            {
                var f = IL2CPP.il2cpp_class_get_field_from_name(k, name);
                if (f != IntPtr.Zero) return _offsets[key] = (int)IL2CPP.il2cpp_field_get_offset(f);
            }
            throw new MissingFieldException("Field not found: " + name);
        }

        public static IntPtr Class(IntPtr obj) => IL2CPP.il2cpp_object_get_class(obj);
        public static IntPtr Ptr(IntPtr obj, int offset) => *(IntPtr*)((byte*)obj + offset);
        public static uint UInt(IntPtr obj, int offset) => *(uint*)((byte*)obj + offset);
        public static ushort UShort(IntPtr obj, int offset) => *(ushort*)((byte*)obj + offset);

        public static string ClassName(IntPtr obj) =>
            System.Runtime.InteropServices.Marshal.PtrToStringUTF8(IL2CPP.il2cpp_class_get_name(Class(obj)));

        private static int Clamp(int n, IntPtr array) => Math.Min(n, (int)*(long*)((byte*)array + ArrayLength));

        /// <summary>Items of a List&lt;reference type&gt;.</summary>
        public static void List(IntPtr list, List<IntPtr> result)
        {
            result.Clear();
            if (list == IntPtr.Zero) return;
            var k = Class(list);
            var items = Ptr(list, Offset(k, "_items"));
            if (items == IntPtr.Zero) return;
            int n = Clamp(*(int*)((byte*)list + Offset(k, "_size")), items);
            for (int i = 0; i < n; i++)
            {
                var p = *(IntPtr*)((byte*)items + ArrayData + i * 8);
                if (p != IntPtr.Zero) result.Add(p);
            }
        }

        /// <summary>Items of a reference type array.</summary>
        public static void Array(IntPtr array, List<IntPtr> result)
        {
            result.Clear();
            if (array == IntPtr.Zero) return;
            int n = (int)*(long*)((byte*)array + ArrayLength);
            for (int i = 0; i < n; i++)
            {
                var p = *(IntPtr*)((byte*)array + ArrayData + i * 8);
                if (p != IntPtr.Zero) result.Add(p);
            }
        }

        /// <summary>Items of a HashSet&lt;reference type&gt;. Slots are {int hash, int next, T value}; removed slots hold null.</summary>
        public static void Set(IntPtr set, List<IntPtr> result)
        {
            result.Clear();
            if (set == IntPtr.Zero) return;
            var k = Class(set);
            var slots = Ptr(set, Offset(k, "_slots"));
            if (slots == IntPtr.Zero) return;
            int n = Clamp(*(int*)((byte*)set + Offset(k, "_lastIndex")), slots);
            for (int i = 0; i < n; i++)
            {
                byte* s = (byte*)slots + ArrayData + i * 16;
                var p = *(IntPtr*)(s + 8);
                if (*(int*)s >= 0 && p != IntPtr.Zero) result.Add(p);
            }
        }

        /// <summary>Entries of a Dictionary&lt;ushort, reference type&gt;: {int hash, int next, ushort key, T value}; removed entries hold null.</summary>
        public static void Dictionary(IntPtr dic, List<(ushort key, IntPtr value)> result)
        {
            result.Clear();
            if (dic == IntPtr.Zero) return;
            var k = Class(dic);
            var entries = Ptr(dic, Offset(k, "_entries"));
            if (entries == IntPtr.Zero) return;
            int n = Clamp(*(int*)((byte*)dic + Offset(k, "_count")), entries);
            for (int i = 0; i < n; i++)
            {
                byte* e = (byte*)entries + ArrayData + i * 24;
                var p = *(IntPtr*)(e + 16);
                if (*(int*)e >= 0 && p != IntPtr.Zero) result.Add((*(ushort*)(e + 8), p));
            }
        }
    }
}
