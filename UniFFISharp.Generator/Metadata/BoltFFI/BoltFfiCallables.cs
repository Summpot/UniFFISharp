using System.Collections.Generic;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

public sealed class BoltFfiFunctionDecl
{
    public JsonNode? RawNode { get; set; }
    public BoltFfiCanonicalName Name { get; set; } = new();
    public string Symbol { get; set; } = string.Empty;
    public bool IsAsync { get; set; }
    public bool HasError { get; set; }
    public string AsyncPollSymbol { get; set; } = string.Empty;
    public string AsyncCompleteSymbol { get; set; } = string.Empty;
    public string AsyncCancelSymbol { get; set; } = string.Empty;
    public string AsyncFreeSymbol { get; set; } = string.Empty;
    public BoltFfiType? ErrorType { get; set; }
    public BoltFfiType ReturnType { get; set; } = new();
    public List<BoltFfiParamDecl> Parameters { get; set; } = new();
    public string? DocComment { get; set; }

    public static BoltFfiFunctionDecl FromJson(JsonNode? node)
    {
        var func = new BoltFfiFunctionDecl { RawNode = node };
        if (node == null) return func;

        func.DocComment = DeclarationText.Documentation(node);
        func.Name = BoltFfiCanonicalName.FromJson(node["name"]);

        var symbol = node["symbol"] ?? node["target"];
        func.Symbol = symbol is JsonString text
            ? text.Value
            : (symbol?["name"] ?? symbol?["symbol"])?.AsString() ?? string.Empty;
        if (node["callable"] is not { } callable) return func;

        func.ReadExecution(callable["execution"]);
        if (callable["error"] is JsonObject error && error["None"] == null)
        {
            func.HasError = true;
            func.ErrorType = BoltFfiType.FromError(error);
        }
        func.ReturnType = BoltFfiType.FromReturn(callable["returns"] ?? node["returns"]);
        if (callable["params"] is JsonArray parameters)
        {
            foreach (var p in parameters.Items)
            {
                func.Parameters.Add(new BoltFfiParamDecl
                {
                    Name = BoltFfiCanonicalName.FromJson(p["name"]).ToCamelCase(),
                    Type = BoltFfiType.ReadParamPayload(p["payload"] ?? p["plan"] ?? p["ty"], out bool transfersClass),
                    TransfersClass = transfersClass,
                    DefaultValue = DeclarationText.DefaultValue(p),
                    DocComment = DeclarationText.Documentation(p)
                });
            }
        }
        return func;
    }

    private void ReadExecution(JsonNode? execution)
    {
        IsAsync = execution?.AsString() == "Async" || execution?["Async"] != null || execution?["Asynchronous"] != null;
        if (!IsAsync) return;

        var handle = execution?["PollHandle"] ?? execution?["Asynchronous"]?["PollHandle"];
        AsyncPollSymbol = ProtocolSymbol.Read(handle, "poll");
        AsyncCompleteSymbol = ProtocolSymbol.Read(handle, "complete");
        AsyncCancelSymbol = ProtocolSymbol.Read(handle, "cancel");
        AsyncFreeSymbol = ProtocolSymbol.Read(handle, "free");

        // An explicit poll symbol selects the entire group, including any omitted entries.
        if (AsyncPollSymbol.Length != 0 || Symbol.Length == 0) return;
        const string prefix = "boltffi_";
        string baseSym = Symbol.StartsWith(prefix) ? Symbol.Substring(prefix.Length) : Symbol;
        AsyncPollSymbol = $"boltffi_async_{baseSym}_poll";
        AsyncCompleteSymbol = $"boltffi_async_{baseSym}_complete";
        AsyncCancelSymbol = $"boltffi_async_{baseSym}_cancel";
        AsyncFreeSymbol = $"boltffi_async_{baseSym}_free";
    }

    internal static void ReadMethods(JsonNode? node, List<BoltFfiFunctionDecl> methods)
    {
        if (node is not JsonArray array) return;
        foreach (var item in array.Items) methods.Add(FromJson(item));
    }
}

internal static class ProtocolSymbol
{
    internal static string Read(JsonNode? protocol, string key, string fallback = "")
    {
        var entry = protocol?[key];
        var symbol = entry?["name"]?.AsString() ?? entry?.AsString();
        return string.IsNullOrEmpty(symbol) ? fallback : symbol!;
    }
}

public sealed class BoltFfiParamDecl
{
    internal bool TransfersClass { get; set; }
    public string Name { get; set; } = string.Empty;
    public BoltFfiType Type { get; set; } = new();
    public string? DefaultValue { get; set; }
    public string? DocComment { get; set; }
}

public sealed class BoltFfiClassDecl
{
    public BoltFfiCanonicalName Name { get; set; } = new();
    public string ReleaseSymbol { get; set; } = string.Empty;
    public List<BoltFfiFunctionDecl> Initializers { get; set; } = new();
    public List<BoltFfiFunctionDecl> Methods { get; set; } = new();
    public string? DocComment { get; set; }

    public static BoltFfiClassDecl FromJson(JsonNode? node)
    {
        var cls = new BoltFfiClassDecl();
        if (node == null) return cls;

        cls.DocComment = DeclarationText.Documentation(node);
        cls.Name = BoltFfiCanonicalName.FromJson(node["name"]);
        cls.ReleaseSymbol = node["release_symbol"]?.AsString()
            ?? node["release_entry"]?.AsString()
            ?? node["release"]?.AsString()
            ?? node["release"]?["symbol"]?.AsString()
            ?? node["release"]?["name"]?.AsString()
            ?? string.Empty;

        BoltFfiFunctionDecl.ReadMethods(node["initializers"], cls.Initializers);
        BoltFfiFunctionDecl.ReadMethods(node["methods"], cls.Methods);
        return cls;
    }
}

public sealed class BoltFfiCallbackDecl
{
    public BoltFfiCanonicalName Name { get; set; } = new();
    public string RegisterSymbol { get; set; } = string.Empty;
    public string CreateHandleSymbol { get; set; } = string.Empty;
    public List<BoltFfiFunctionDecl> Methods { get; set; } = new();
    public string? DocComment { get; set; }

    public static BoltFfiCallbackDecl FromJson(JsonNode? node)
    {
        var cb = new BoltFfiCallbackDecl();
        if (node == null) return cb;
        cb.DocComment = DeclarationText.Documentation(node);
        cb.Name = BoltFfiCanonicalName.FromJson(node["name"]);

        var protocol = node["protocol"];
        string name = cb.Name.ToSnakeCase();
        cb.RegisterSymbol = ProtocolSymbol.Read(protocol, "register", $"boltffi_register_callback_{name}");
        cb.CreateHandleSymbol = ProtocolSymbol.Read(protocol, "create_handle", $"boltffi_create_callback_{name}");

        var methods = node["methods"] ?? protocol?["methods"] ?? protocol?["vtable"]?["methods"];
        BoltFfiFunctionDecl.ReadMethods(methods, cb.Methods);
        return cb;
    }
}

internal enum StreamBatch { Legacy, Direct, Encoded }

public sealed class BoltFfiStreamDecl
{
    internal StreamBatch Batch { get; private set; }
    internal int ItemSize { get; private set; }
    internal BoltFfiType? Owner { get; private set; }
    public BoltFfiCanonicalName Name { get; set; } = new();
    public BoltFfiType ItemType { get; set; } = new();
    public string SubscribeSymbol { get; set; } = string.Empty;
    public string PopBatchSymbol { get; set; } = string.Empty;
    public string WaitSymbol { get; set; } = string.Empty;
    public string PollSymbol { get; set; } = string.Empty;
    public string UnsubscribeSymbol { get; set; } = string.Empty;
    public string FreeSymbol { get; set; } = string.Empty;
    public string? DocComment { get; set; }

    public static BoltFfiStreamDecl FromJson(JsonNode? node)
    {
        var s = new BoltFfiStreamDecl();
        if (node == null) return s;
        s.DocComment = DeclarationText.Documentation(node);
        s.Name = BoltFfiCanonicalName.FromJson(node["name"]);
        var item = node["item"];
        if (item?["ty"] == null && (item?["Direct"] ?? item?["Encoded"]) is JsonObject)
        {
            s.ItemType = BoltFfiType.FromParamPlan(item);
            if (item?["Direct"] is { } direct)
            {
                s.Batch = StreamBatch.Direct;
                long? size = direct["size"]?.AsInt64();
                s.ItemSize = size is > 0 and <= int.MaxValue ? (int)size.Value : 0;
            }
            else s.Batch = StreamBatch.Encoded;

            if (node["owner"] is { } owner and not JsonNull)
                s.Owner = BoltFfiType.Class(owner.ToString() ?? string.Empty);
        }
        else
        {
            // The original item and item.ty forms use counted buffers, even for scalars.
            s.ItemType = BoltFfiType.FromJson(item?["ty"] ?? item);
        }
        var protocol = node["protocol"];
        string prefix = $"boltffi_stream_{s.Name.ToSnakeCase()}_";
        string Entry(string key) => ProtocolSymbol.Read(protocol, key, prefix + key);

        s.SubscribeSymbol = Entry("subscribe");
        s.PopBatchSymbol = Entry("pop_batch");
        s.WaitSymbol = Entry("wait");
        s.PollSymbol = Entry("poll");
        s.UnsubscribeSymbol = Entry("unsubscribe");
        s.FreeSymbol = Entry("free");
        return s;
    }
}
