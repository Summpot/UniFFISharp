using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UniFFISharp.Generator;

internal static class AnalyzerDependencies
{
    private static readonly Assembly Analyzer = typeof(AnalyzerDependencies).Assembly;

    // The project embeds exactly the parser files from AnalyzerDependencies.props.
    private static readonly string[] Names = Analyzer.GetManifestResourceNames()
        .Where(file => file.StartsWith("AsmResolver.", StringComparison.Ordinal) && file.EndsWith(".dll", StringComparison.Ordinal))
        .Select(Path.GetFileNameWithoutExtension).ToArray();

    // The netstandard analyzer also runs on hosts without AssemblyLoadContext.
    internal static void Initialize()
    {
        try
        {
            var type = Type.GetType("System.Runtime.Loader.AssemblyLoadContext, System.Runtime.Loader")
                    ?? Type.GetType("System.Runtime.Loader.AssemblyLoadContext");
            var context = type?.GetMethod("GetLoadContext", [typeof(Assembly)])?.Invoke(null, [Analyzer]);
            var load = type?.GetMethod("LoadFromStream", [typeof(Stream)]);
            if (type != null && context != null && load != null)
            {
                Preload(type, context, load);
                return;
            }
        }
        catch
        {
            // The host may not expose all the load-context APIs.
        }

        AppDomain.CurrentDomain.AssemblyResolve += static (_, args) => Resolve(new AssemblyName(args.Name));
    }

    private static void Preload(Type type, object context, MethodInfo load)
    {
        // When an older parser occupies a name, let the host resolve the
        // entire group first. Mixing two copies breaks type identity.
        var existing = type.GetProperty("Assemblies")?.GetValue(context) as IEnumerable<Assembly>;
        var held = existing?.Select(a => a.GetName())
            .Where(a => Names.Contains(a.Name, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(a => a.Name, a => a.Version, StringComparer.OrdinalIgnoreCase);
        bool isolate = held is { Count: > 0 } && Analyzer.GetReferencedAssemblies()
            .Any(r => held.TryGetValue(r.Name, out var version) && r.Version > version);
        bool collectible = type.GetProperty("IsCollectible")?.GetValue(context) is true;
        var target = isolate ? Activator.CreateInstance(type, ["UniFFISharp.Parser", collectible]) : context;

        var loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Names)
        {
            if (!isolate && held?.ContainsKey(name) == true) continue;
            using var stream = Analyzer.GetManifestResourceStream(name + ".dll");
            if (stream != null) loaded.Add(name, (Assembly)load.Invoke(target, [stream]));
        }
        if (!isolate) return;

        // Keep the fallback local. A domain-wide handler would pin the
        // analyzer after the compiler unloads this context.
        var resolving = type.GetEvent("Resolving")!;
        var unloading = type.GetEvent("Unloading")!;
        Func<object, AssemblyName, Assembly?> resolver = (_, name) => loaded.TryGetValue(name.Name, out var a) ? a : null;
        var handler = Bind(resolving, resolver);
        Action<object> detach = sender =>
        {
            resolving.RemoveEventHandler(sender, handler);
            if (collectible) type.GetMethod("Unload")!.Invoke(target, null);
        };
        unloading.AddEventHandler(context, Bind(unloading, detach));
        resolving.AddEventHandler(context, handler);
    }

    // Match the host's delegate type so the handler can coexist with its own.
    private static Delegate Bind(EventInfo hostEvent, Delegate callback) =>
        Delegate.CreateDelegate(hostEvent.EventHandlerType!, callback.Target, callback.Method);

    internal static Assembly? Resolve(AssemblyName requested)
    {
        // A framework host can ask for unrelated assemblies through this event.
        var resource = Names.FirstOrDefault(name => string.Equals(name, requested.Name, StringComparison.OrdinalIgnoreCase));
        if (resource == null) return null;

        using var stream = Analyzer.GetManifestResourceStream(resource + ".dll");
        if (stream == null) return null;
        using var reader = new BinaryReader(stream);
        return Assembly.Load(reader.ReadBytes(checked((int)stream.Length)));
    }
}
