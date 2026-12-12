using UniFFISharp.Generator.Codegen;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_GeneratesExpectedStructures()
    {
        var env = GeometryFixture.Bolt();
        string source = BoltFfiCodeGenerator.Generate(env, "geometry_core.dll", "Geometry.Core");

        // 1. Namespace
        Assert.Contains("namespace Geometry.Core", source);

        // 2. Shared Runtime reference
        Assert.Contains("using UniFFISharp.BoltFfi;", source);

        // 3. Direct Struct (Blittable)
        Assert.Contains("public partial record struct Point(double X, double Y)", source);
        Assert.Contains("internal static Point Decode(ref WireReader reader)", source);

        // 4. Enum
        Assert.Contains("public enum ShapeKind", source);
        Assert.Contains("Circle = 0,", source);
        Assert.Contains("Square = 1,", source);

        // 5. Class Handle with IDisposable and Interface
        Assert.Contains("public partial interface ICanvasRenderer : IDisposable", source);
        Assert.Contains("public partial class CanvasRenderer : ICanvasRenderer, IDisposable", source);
        Assert.Contains("private nint handle;", source);
        Assert.Contains("internal CanvasRenderer(nint handle, bool isHandle)", source);
        Assert.Contains("internal nint GetHandle()", source);
        Assert.Contains("NativeMethods.boltffi_class_release_canvas_renderer(", source);

        // 6. Native Methods
        Assert.Contains("internal static partial class NativeMethods", source);
        Assert.Contains("private const string NativeLib = \"geometry_core\";", source);
        Assert.Contains("[DllImport(NativeLib, EntryPoint = \"boltffi_function_create_point\", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]", source);
        Assert.Contains("internal static extern Point boltffi_function_create_point(double x, double y);", source);
        Assert.Contains("[DllImport(NativeLib, EntryPoint = \"boltffi_class_release_canvas_renderer\", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]", source);
        Assert.Contains("internal static extern void boltffi_class_release_canvas_renderer(nint handle);", source);

        // 7. Public Friendly Methods
        Assert.Contains("public static partial class GeometryCoreMethods", source);
        Assert.Contains("public static Point CreatePoint(double x, double y)", source);
        Assert.Contains("public static Task<string> RenderAsync(CanvasRenderer renderer, string title, CancellationToken cancellationToken = default)", source);
        Assert.Contains("renderer.GetHandle()", source);
        Assert.Contains("title_wire", source);
        Assert.Contains(".ReadString()", source);
    }

    [Fact]
    public void BoltFfiCodeGenerator_GeneratesSyntaxWithZeroErrors()
    {
        var env = GeometryFixture.Bolt();
        string source = BoltFfiCodeGenerator.Generate(env, "geometry_core.dll", "Geometry.Core");

        GeneratedBindings.AssertCompiles(source);
    }
}
