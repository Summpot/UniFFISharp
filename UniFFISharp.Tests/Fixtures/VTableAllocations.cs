using System.Reflection;

namespace UniFFISharp.Tests;

internal static class VTableAllocations
{
    internal static int Outstanding(Assembly assembly) =>
        (int)assembly.GetType("Demo.Marshal", true)!.GetField("Outstanding")!.GetValue(null)!;

    internal const string Source = """
        using System;
        using Interop = System.Runtime.InteropServices.Marshal;

        namespace Demo;

        internal static class Marshal
        {
            public static int Outstanding;
            public static nint AllocHGlobal(int size)
            {
                var p = Interop.AllocHGlobal(size);
                Outstanding++;
                return p;
            }
            public static void FreeHGlobal(nint pointer)
            {
                Interop.FreeHGlobal(pointer);
                Outstanding--;
            }
        }
        """;
}
