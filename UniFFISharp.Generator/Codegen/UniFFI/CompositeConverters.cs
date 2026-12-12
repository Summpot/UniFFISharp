using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateCompositeConverters(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes,
        ComponentInterface ci, string crateNorm, Func<string, string>? namespaceResolver, CodeGeneratorOptions options)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Visit(UniFFIType? type)
        {
            if (type == null) return;
            Visit(type.InnerType);
            Visit(type.KeyType);
            Visit(type.ValueType);

            string? identifier = TypeHelper.ContainerIdentifier(type);
            if (identifier == null || !seen.Add(identifier)) return;

            switch (type.Kind)
            {
                case TypeKind.Option:
                    GenerateOptionalConverter(cb, sizes, type, crateNorm, namespaceResolver, ci, options);
                    break;
                case TypeKind.Sequence:
                    GenerateSequenceConverter(cb, sizes, type, crateNorm, namespaceResolver);
                    break;
                case TypeKind.Map:
                    GenerateMapConverter(cb, sizes, type, crateNorm, namespaceResolver);
                    break;
                case TypeKind.Set:
                    GenerateSetConverter(cb, sizes, type, crateNorm, namespaceResolver);
                    break;
            }
        }

        foreach (var fn in ci.Functions)
        {
            foreach (var p in fn.Inputs) Visit(p.Type);
            Visit(fn.ReturnType);
            Visit(fn.Throws);
        }
        foreach (var rec in ci.Records)
        {
            foreach (var f in rec.Fields) Visit(f.Type);
        }
        foreach (var enm in ci.Enums)
        {
            foreach (var v in enm.Variants)
            {
                foreach (var f in v.Fields) Visit(f.Type);
            }
        }
        foreach (var obj in ci.Objects)
        {
            foreach (var ctor in obj.Constructors)
            {
                foreach (var p in ctor.Inputs) Visit(p.Type);
                Visit(ctor.Throws);
            }
            foreach (var m in obj.Methods)
            {
                foreach (var p in m.Inputs) Visit(p.Type);
                Visit(m.ReturnType);
                Visit(m.Throws);
            }
        }
        foreach (var cbi in ci.CallbackInterfaces)
        {
            foreach (var m in cbi.Methods)
            {
                foreach (var p in m.Inputs) Visit(p.Type);
                Visit(m.ReturnType);
                Visit(m.Throws);
            }
        }
    }

    private static void ReadCollectionCount(CSharpCodeBuilder cb, string kind, int minimumBytes)
    {
        cb.AppendLine("int count = stream.ReadInt32();");
        // Empty records consume no bytes. All other counts are bounded before allocation.
        string condition = minimumBytes switch
        {
            > 1 => $"count < 0 || (long)count * {minimumBytes} > stream.Remaining",
            1 => "count < 0 || count > stream.Remaining",
            _ => "count < 0"
        };
        using (cb.Block($"if ({condition})"))
        {
            string detail = minimumBytes > 0
                ? $"{kind} count {{count}} exceeds remaining buffer bytes {{stream.Remaining}}"
                : $"negative {kind} count {{count}}";
            cb.AppendLine($"throw new UniffiException($\"Corrupt stream: {detail}\");");
        }
    }

    private static void GenerateOptionalConverter(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes, UniFFIType type, string crateNorm, Func<string, string>? namespaceResolver, ComponentInterface ci, CodeGeneratorOptions options)
    {
        var inner = type.InnerType!;
        string innerCsType = TypeHelper.ToCSharpType(inner, crateNorm, namespaceResolver);
        string innerConverter = TypeHelper.ConverterInstance(inner, crateNorm, namespaceResolver);
        string valExpr = TypeHelper.IsCSharpValueType(inner, ci, options.EffectiveUseNativeUnions) ? "value.Value" : "value!";
        string writeExpr = TypeHelper.ConverterWriteExpr(inner, valExpr, "stream", crateNorm, namespaceResolver);
        string readExpr = TypeHelper.ConverterReadExpr(inner, "stream", crateNorm, namespaceResolver);
        string convName = TypeHelper.ConverterClassName(type);
        bool isFixed = sizes.TryGetSize(inner, out int innerSize);

        using (cb.Block($"internal sealed partial class {convName} : FfiConverterRustBuffer<{innerCsType}?>"))
        {
            BufferConverterMembers(cb, convName);
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override int AllocationSize({innerCsType}? value)"))
            {
                if (isFixed)
                {
                    cb.AppendLine($"return value == null ? 1 : {1 + innerSize};");
                }
                else
                {
                    cb.AppendLine("if (value == null) return 1;");
                    cb.AppendLine($"return 1 + {innerConverter}.AllocationSize({valExpr});");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override void Write({innerCsType}? value, ref BigEndianStream stream)"))
            {
                using (cb.Block("if (value == null)"))
                {
                    cb.AppendLine("stream.WriteUInt8(0);");
                    cb.AppendLine("return;");
                }
                cb.AppendLine("stream.WriteUInt8(1);");
                cb.AppendLine($"{writeExpr};");
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override {innerCsType}? Read(ref BigEndianStream stream)"))
            {
                using (cb.Block("if (stream.ReadUInt8() == 0)"))
                {
                    cb.AppendLine("return null;");
                }
                cb.AppendLine($"return {readExpr};");
            }
        }
        cb.AppendLine();
    }

    private static void GenerateSequenceConverter(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes, UniFFIType type, string crateNorm, Func<string, string>? namespaceResolver)
    {
        var inner = type.InnerType!;
        string innerCsType = TypeHelper.ToCSharpType(inner, crateNorm, namespaceResolver);
        string innerConverter = TypeHelper.ConverterInstance(inner, crateNorm, namespaceResolver);
        string convName = TypeHelper.ConverterClassName(type);

        using (cb.Block($"internal sealed partial class {convName} : FfiConverterRustBuffer<List<{innerCsType}>>"))
        {
            BufferConverterMembers(cb, convName);
            cb.AppendLine();
            if (TypeHelper.IsFfiPrimitive(inner))
            {
                string typeIdent = TypeHelper.ToTypeIdentifier(inner);
                sizes.TryGetSize(inner, out int elemSize);
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override int AllocationSize(List<{innerCsType}> value)"))
                {
                    cb.AppendLine($"return value == null ? 4 : checked(4 + value.Count * {elemSize});");
                }
                cb.AppendLine();
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override void Write(List<{innerCsType}> value, ref BigEndianStream stream)"))
                {
                    cb.AppendLine($"stream.Write{typeIdent}List(value);");
                }
                cb.AppendLine();
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override List<{innerCsType}> Read(ref BigEndianStream stream)"))
                {
                    cb.AppendLine($"return stream.Read{typeIdent}List();");
                }
            }
            else
            {
                bool isFixed = sizes.TryGetSize(inner, out int elemSize);
                string writeItemExpr = TypeHelper.ConverterWriteExpr(inner, "span[i]", "stream", crateNorm, namespaceResolver);
                string readItemExpr = TypeHelper.ConverterReadExpr(inner, "stream", crateNorm, namespaceResolver);
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override int AllocationSize(List<{innerCsType}> value)"))
                {
                    if (isFixed)
                    {
                        cb.AppendLine($"return value == null ? 4 : checked(4 + value.Count * {elemSize});");
                    }
                    else
                    {
                        cb.AppendLine("if (value == null) return 4;");
                        cb.AppendLine("int size = 4;");
                        cb.AppendLine("var span = CollectionsMarshal.AsSpan(value);");
                        using (cb.Block("for (int i = 0; i < span.Length; i++)"))
                        {
                            cb.AppendLine($"size += {innerConverter}.AllocationSize(span[i]);");
                        }
                        cb.AppendLine("return size;");
                    }
                }
                cb.AppendLine();
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override void Write(List<{innerCsType}> value, ref BigEndianStream stream)"))
                {
                    using (cb.Block("if (value == null)"))
                    {
                        cb.AppendLine("stream.WriteInt32(0);");
                        cb.AppendLine("return;");
                    }
                    cb.AppendLine("var span = CollectionsMarshal.AsSpan(value);");
                    cb.AppendLine("stream.WriteInt32(span.Length);");
                    using (cb.Block("for (int i = 0; i < span.Length; i++)"))
                    {
                        cb.AppendLine($"{writeItemExpr};");
                    }
                }
                cb.AppendLine();
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public override List<{innerCsType}> Read(ref BigEndianStream stream)"))
                {
                    ReadCollectionCount(cb, "sequence", isFixed ? elemSize : 1);
                    cb.AppendLine($"if (count == 0) return new List<{innerCsType}>(0);");
                    cb.AppendLine($"var list = new List<{innerCsType}>(count);");
                    cb.AppendLine("CollectionsMarshal.SetCount(list, count);");
                    cb.AppendLine("var dest = CollectionsMarshal.AsSpan(list);");
                    using (cb.Block("for (int i = 0; i < dest.Length; i++)"))
                    {
                        cb.AppendLine($"dest[i] = {readItemExpr};");
                    }
                    cb.AppendLine("return list;");
                }
            }
        }
        cb.AppendLine();
    }

    private static void GenerateMapConverter(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes, UniFFIType type, string crateNorm, Func<string, string>? namespaceResolver)
    {
        var key = type.KeyType!;
        var val = type.ValueType!;
        string keyCsType = TypeHelper.ToCSharpType(key, crateNorm, namespaceResolver);
        string valCsType = TypeHelper.ToCSharpType(val, crateNorm, namespaceResolver);
        string keyConverter = TypeHelper.ConverterInstance(key, crateNorm, namespaceResolver);
        string valConverter = TypeHelper.ConverterInstance(val, crateNorm, namespaceResolver);
        string keyWriteExpr = TypeHelper.ConverterWriteExpr(key, "kv.Key", "stream", crateNorm, namespaceResolver);
        string valWriteExpr = TypeHelper.ConverterWriteExpr(val, "kv.Value", "stream", crateNorm, namespaceResolver);
        string keyReadExpr = TypeHelper.ConverterReadExpr(key, "stream", crateNorm, namespaceResolver);
        string valReadExpr = TypeHelper.ConverterReadExpr(val, "stream", crateNorm, namespaceResolver);
        string convName = TypeHelper.ConverterClassName(type);

        bool keyFixed = sizes.TryGetSize(key, out int keySize);
        bool valFixed = sizes.TryGetSize(val, out int valSize);
        bool isFixed = keyFixed && valFixed;
        int pairSize = isFixed ? (keySize + valSize) : 2;
        string keySizeExpr = keyFixed ? keySize.ToString() : $"{keyConverter}.AllocationSize(kv.Key)";
        string valSizeExpr = valFixed ? valSize.ToString() : $"{valConverter}.AllocationSize(kv.Value)";

        using (cb.Block($"internal sealed partial class {convName} : FfiConverterRustBuffer<Dictionary<{keyCsType}, {valCsType}>>"))
        {
            BufferConverterMembers(cb, convName);
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override int AllocationSize(Dictionary<{keyCsType}, {valCsType}> value)"))
            {
                if (isFixed)
                {
                    cb.AppendLine($"return value == null ? 4 : checked(4 + value.Count * {pairSize});");
                }
                else
                {
                    cb.AppendLine("if (value == null) return 4;");
                    cb.AppendLine("int size = 4;");
                    using (cb.Block("foreach (var kv in value)"))
                    {
                        cb.AppendLine($"size += {keySizeExpr} + {valSizeExpr};");
                    }
                    cb.AppendLine("return size;");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override void Write(Dictionary<{keyCsType}, {valCsType}> value, ref BigEndianStream stream)"))
            {
                using (cb.Block("if (value == null)"))
                {
                    cb.AppendLine("stream.WriteInt32(0);");
                    cb.AppendLine("return;");
                }
                cb.AppendLine("stream.WriteInt32(value.Count);");
                using (cb.Block("foreach (var kv in value)"))
                {
                    cb.AppendLine($"{keyWriteExpr};");
                    cb.AppendLine($"{valWriteExpr};");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override Dictionary<{keyCsType}, {valCsType}> Read(ref BigEndianStream stream)"))
            {
                ReadCollectionCount(cb, "map", pairSize);
                cb.AppendLine($"var dict = new Dictionary<{keyCsType}, {valCsType}>(count);");
                using (cb.Block("for (int i = 0; i < count; i++)"))
                {
                    cb.AppendLine($"var k = {keyReadExpr};");
                    cb.AppendLine($"var v = {valReadExpr};");
                    cb.AppendLine("dict[k] = v;");
                }
                cb.AppendLine("return dict;");
            }
        }
        cb.AppendLine();
    }

    private static void GenerateSetConverter(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes, UniFFIType type, string crateNorm, Func<string, string>? namespaceResolver)
    {
        var inner = type.InnerType!;
        string innerCsType = TypeHelper.ToCSharpType(inner, crateNorm, namespaceResolver);
        string innerConverter = TypeHelper.ConverterInstance(inner, crateNorm, namespaceResolver);
        string writeItemExpr = TypeHelper.ConverterWriteExpr(inner, "item", "stream", crateNorm, namespaceResolver);
        string readItemExpr = TypeHelper.ConverterReadExpr(inner, "stream", crateNorm, namespaceResolver);
        string convName = TypeHelper.ConverterClassName(type);

        bool isFixed = sizes.TryGetSize(inner, out int elemSize);
        int minBytes = isFixed ? elemSize : 1;

        using (cb.Block($"public sealed partial class {convName} : FfiConverterRustBuffer<HashSet<{innerCsType}>>"))
        {
            BufferConverterMembers(cb, convName);
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override int AllocationSize(HashSet<{innerCsType}> value)"))
            {
                if (isFixed)
                {
                    cb.AppendLine($"return value == null ? 4 : checked(4 + value.Count * {elemSize});");
                }
                else
                {
                    cb.AppendLine("if (value == null) return 4;");
                    cb.AppendLine("int size = 4;");
                    using (cb.Block("foreach (var item in value)"))
                    {
                        cb.AppendLine($"size += {innerConverter}.AllocationSize(item);");
                    }
                    cb.AppendLine("return size;");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override void Write(HashSet<{innerCsType}> value, ref BigEndianStream stream)"))
            {
                using (cb.Block("if (value == null)"))
                {
                    cb.AppendLine("stream.WriteInt32(0);");
                    cb.AppendLine("return;");
                }
                cb.AppendLine("stream.WriteInt32(value.Count);");
                using (cb.Block("foreach (var item in value)"))
                {
                    cb.AppendLine($"{writeItemExpr};");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override HashSet<{innerCsType}> Read(ref BigEndianStream stream)"))
            {
                ReadCollectionCount(cb, "set", minBytes);
                cb.AppendLine($"var set = new HashSet<{innerCsType}>(count);");
                using (cb.Block("for (int i = 0; i < count; i++)"))
                {
                    cb.AppendLine($"set.Add({readItemExpr});");
                }
                cb.AppendLine("return set;");
            }
        }
        cb.AppendLine();
    }
}
