using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void FixedRecordSizesReuseSharedChildrenAndRefreshBetweenGenerations()
    {
        var ci = new ComponentInterface();
        var type = UniFFIType.Primitive(TypeKind.UInt8);
        for (int i = 0; i < 22; i++)
        {
            var record = new RecordMetadata { Name = $"Level{i}", Fields = { new() { Type = type }, new() { Type = type } } };
            ci.Records.Add(record);
            type = new UniFFIType { Kind = TypeKind.Record, Name = record.Name };
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(TypeHelper.TryGetFixedAllocationSize(type, ci, out int size));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1 << 22, size);
        Assert.True(allocated < 100_000, $"Allocated {allocated} bytes for 22 unique records");
        ci.Records[0].Fields[0].Type = type;
        Assert.False(TypeHelper.TryGetFixedAllocationSize(type, ci, out _));
    }

    [Fact]
    public void UniFFI_CodeGenerator_EmitsOptimizedAllocationSize_StaticPrimitives_StateLayout_AndCallbacks()
    {
        var pointType = new UniFFIType { Kind = TypeKind.Record, Name = "point3d" };
        var ci = new ComponentInterface
        {
            CrateName = "perf_crate",
            Namespace = "Perf.Test",
            Records =
            {
                new RecordMetadata
                {
                    Name = "point3d",
                    Fields =
                    {
                        new FieldMetadata { Name = "x", Type = UniFFIType.Primitive(TypeKind.Float64) },
                        new FieldMetadata { Name = "y", Type = UniFFIType.Primitive(TypeKind.Float64) },
                        new FieldMetadata { Name = "z", Type = UniFFIType.Primitive(TypeKind.Float64) }
                    }
                }
            },
            Objects =
            {
                new ObjectMetadata
                {
                    Name = "item_stream",
                    Methods =
                    {
                        new MethodMetadata
                        {
                            Name = "next",
                            IsAsync = true,
                            ReturnType = new UniFFIType { Kind = TypeKind.Option, InnerType = UniFFIType.Primitive(TypeKind.Int32) }
                        }
                    }
                }
            },
            CallbackInterfaces =
            {
                new CallbackInterfaceMetadata
                {
                    Name = "progress_cb",
                    Methods =
                    {
                        new TraitMethodMetadata
                        {
                            Name = "on_step",
                            Inputs = { new FnParamMetadata { Name = "pct", Type = UniFFIType.Primitive(TypeKind.Int32) } }
                        },
                        new TraitMethodMetadata
                        {
                            Name = "compute_async",
                            IsAsync = true,
                            ReturnType = UniFFIType.Primitive(TypeKind.Int32)
                        }
                    }
                }
            },
            Functions =
            {
                new FnMetadata
                {
                    Name = "process",
                    Checksum = 42,
                    Inputs =
                    {
                        new FnParamMetadata { Name = "pts", Type = new UniFFIType { Kind = TypeKind.Sequence, InnerType = pointType } },
                        new FnParamMetadata { Name = "map", Type = new UniFFIType { Kind = TypeKind.Map, KeyType = UniFFIType.Primitive(TypeKind.Int32), ValueType = pointType } },
                        new FnParamMetadata { Name = "opt", Type = new UniFFIType { Kind = TypeKind.Option, InnerType = pointType } }
                    }
                }
            }
        };

        var impls = new[]
        {
            new CallbackImplementationInfo("global::Perf.Test.FastProgress", "FastProgress", true, new List<string> { "IProgressCb" })
        };

        string source = CodeGenerator.Generate(
            ci,
            "perf_crate.dll",
            null,
            new CodeGeneratorOptions { SkipChecksums = false },
            impls);

        GeneratedBindings.AssertCompiles(source, """
            using System.Threading.Tasks;
            namespace Perf.Test;
            public sealed class FastProgress : IProgressCb
            {
                public void OnStep(int pct) { }
                public Task<int> ComputeAsync() => Task.FromResult(42);
            }
            """);

        // O(1) composite AllocationSize
        Assert.Contains("return value == null ? 4 : checked(4 + value.Count * 24);", source);
        Assert.Contains("return value == null ? 4 : checked(4 + value.Count * 28);", source);
        Assert.Contains("return value == null ? 1 : 25;", source);

        // Static primitive read/write calls and Span sequence loop
        Assert.Contains("FfiConverterFloat64.WriteStatic", source);
        Assert.Contains("FfiConverterFloat64.ReadStatic", source);
        Assert.Contains("CollectionsMarshal.AsSpan(value)", source);
        Assert.Contains("CollectionsMarshal.SetCount(list, count)", source);

        // Compact _state object layout + ValueTask stream helper
        Assert.Contains("private long _state = 4L;", source);
        Assert.DoesNotContain("_wasDestroyed", source);
        Assert.Contains("Interlocked.Or(ref _state, 2L)", source);
        Assert.Contains("private ValueTask<int?> NextAsyncValueTask", source);
        Assert.Contains("UniffiRustCallValueTaskAsync", source);

        // Shared library resolver + checksum early exit
        Assert.Contains("UniffiLibraryResolver.Register(", source);
        Assert.Contains("return;", source);

        // Callback GDV & async without Task.Run or .Cts
        Assert.Contains("if (obj is global::Perf.Test.FastProgress direct0)", source);
        Assert.Contains("if (callbackTask.IsCompleted)", source);
        Assert.Contains("CompleteAsyncCallback_ProgressCb_1", source);
        Assert.DoesNotContain("Task.Run(", source);
        Assert.DoesNotContain("futureHandle.Cts", source);

        // SkipChecksums omits checksum invocation and declaration
        string skipSource = CodeGenerator.Generate(ci, "perf_crate.dll", null, new CodeGeneratorOptions { SkipChecksums = true });
        GeneratedBindings.AssertCompiles(skipSource);
        Assert.DoesNotContain("uniffiCheckApiChecksums();", skipSource);
        Assert.DoesNotContain("uniffi_perf_crate_checksum_func_process", skipSource);
    }
}
