using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UniFFISharp.Generator;

internal static class AnalyzerDependencies
{
    // Load dependencies before their dependents. The netstandard analyzer
    // also runs on hosts that do not expose AssemblyLoadContext.
    private static readonly string[] Resources = ["AsmResolver.dll", "AsmResolver.PE.File.dll", "AsmResolver.PE.dll"];

    internal static void Initialize()
    {
        try
        {
            var assembly = typeof(AnalyzerDependencies).Assembly;
            var type = Type.GetType("System.Runtime.Loader.AssemblyLoadContext, System.Runtime.Loader")
                    ?? Type.GetType("System.Runtime.Loader.AssemblyLoadContext");
            var context = type?.GetMethod("GetLoadContext", [typeof(Assembly)])?.Invoke(null, [assembly]);
            var load = type?.GetMethod("LoadFromStream", [typeof(Stream)]);
            if (context != null && load != null)
            {
                foreach (string name in Resources)
                {
                    using var stream = assembly.GetManifestResourceStream(name);
                    if (stream != null) load.Invoke(context, [stream]);
                }
                // A domain-wide event handler would root the entire analyzer
                // after the compiler unloads this context.
                return;
            }
        }
        catch
        {
            // The host can already have loaded one of the bundled assemblies.
            // Keep the fallback available when preloading is not possible.
        }

        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var requestedName = new AssemblyName(args.Name).Name;
            var assembly = typeof(UniFFIGenerator).Assembly;
            var resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith($"{requestedName}.dll", StringComparison.OrdinalIgnoreCase));

            if (resourceName != null)
            {
                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    byte[] data = new byte[stream.Length];
                    stream.Read(data, 0, data.Length);
                    return Assembly.Load(data);
                }
            }
            return null;
        };
    }
}
