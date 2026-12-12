using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace UniFFISharp.Helpers;

public static class UniffiLibraryResolver
{
    private readonly record struct LibraryEntry(string DllName, string ContractSymbol);

    private sealed class AssemblyResolverState
    {
        private readonly ConcurrentDictionary<string, LibraryEntry> libraries = new(StringComparer.Ordinal);
        private bool registered;

        internal void Register(Assembly assembly, string dllName, string contractSymbol)
        {
            // All generated classes in this assembly must see a resolver before
            // their first P/Invoke. Only registration takes this per-assembly lock.
            lock (this)
            {
                var entry = new LibraryEntry(dllName, contractSymbol);
                libraries[dllName] = entry;
                if (!dllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    libraries.TryAdd(dllName + ".dll", entry);

                if (registered) return;
                try
                {
                    NativeLibrary.SetDllImportResolver(assembly, Resolve);
                }
                catch (InvalidOperationException)
                {
                    // The host already owns this assembly's resolver.
                }
                registered = true;
            }
        }

        private IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (libraries.TryGetValue(libraryName, out LibraryEntry entry))
            {
                return LoadEntry(entry, assembly, searchPath);
            }
            if (libraryName == "__Internal")
            {
                foreach (var kvp in libraries)
                {
                    IntPtr handle = LoadEntry(kvp.Value, assembly, searchPath);
                    if (handle != IntPtr.Zero) return handle;
                }
            }
            return IntPtr.Zero;
        }

        private static IntPtr LoadEntry(LibraryEntry entry, Assembly assembly, DllImportSearchPath? searchPath)
        {
            IntPtr mainHandle = NativeLibrary.GetMainProgramHandle();
            if (NativeLibrary.TryGetExport(mainHandle, entry.ContractSymbol, out _))
            {
                return mainHandle;
            }
            if (NativeLibrary.TryLoad(entry.DllName, assembly, searchPath, out IntPtr handle))
            {
                return handle;
            }
            if (!entry.DllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                NativeLibrary.TryLoad(entry.DllName + ".dll", assembly, searchPath, out IntPtr handleDll))
            {
                return handleDll;
            }
            return IntPtr.Zero;
        }
    }

    private static readonly ConditionalWeakTable<Assembly, AssemblyResolverState> s_states = new();

    public static void Register(Assembly assembly, string dllName, string contractSymbol) =>
        s_states.GetOrCreateValue(assembly).Register(assembly, dllName, contractSymbol);
}
