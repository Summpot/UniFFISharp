namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void BufferConverterMembers(CSharpCodeBuilder cb, string converter)
    {
        cb.AppendLine($"public static readonly {converter} INSTANCE = new();");
        cb.AppendLine();
        cb.AppendLine("public override RustBuffer Alloc(int size) => _UniFFILib.Alloc(size);");
        cb.AppendLine("public override void Free(RustBuffer buffer) => _UniFFILib.Free(buffer);");
    }

    private static void GenerateBuiltinConverters(CSharpCodeBuilder cb)
    {
        // String
        using (cb.Block("internal sealed partial class FfiConverterString : FfiConverter<string, RustBuffer>"))
        {
            cb.AppendLine("public static readonly FfiConverterString INSTANCE = new();");
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block("public override string Lift(RustBuffer value)"))
            {
                using (cb.Block("try"))
                {
                    cb.AppendLine("var stream = value.AsStream();");
                    cb.AppendLine("if (stream.Length == 0) return string.Empty;");
                    cb.AppendLine("return global::System.Runtime.InteropServices.Marshal.PtrToStringUTF8(value.data, checked((int)stream.Length))!;");
                }
                using (cb.Block("finally"))
                {
                    cb.AppendLine("_UniFFILib.Free(value);");
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block("public override RustBuffer Lower(string value)"))
            {
                cb.AppendLine("if (string.IsNullOrEmpty(value)) return _UniFFILib.Alloc(0);");
                cb.AppendLine("Span<byte> utf8 = value.Length <= 256 ? stackalloc byte[value.Length * 3] : default;");
                cb.AppendLine("int byteCount = utf8.IsEmpty ? Encoding.UTF8.GetByteCount(value) : Encoding.UTF8.GetBytes(value.AsSpan(), utf8);");
                cb.AppendLine("var buffer = _UniFFILib.Alloc(byteCount);");
                using (cb.Block("try"))
                {
                    cb.AppendLine("buffer.AsWriteableStream().CheckRemaining(byteCount);");
                    using (cb.Block("unsafe"))
                    {
                        cb.AppendLine("var destination = new Span<byte>((void*)buffer.data, byteCount);");
                        cb.AppendLine("if (utf8.IsEmpty) Encoding.UTF8.GetBytes(value.AsSpan(), destination);");
                        cb.AppendLine("else utf8.Slice(0, byteCount).CopyTo(destination);");
                    }
                    cb.AppendLine("buffer.len = (ulong)byteCount;");
                    cb.AppendLine("return buffer;");
                }
                using (cb.Block("catch"))
                {
                    cb.AppendLine("_UniFFILib.Free(buffer);");
                    cb.AppendLine("throw;");
                }
            }
            cb.AppendLine();
            cb.AppendLine("public override int AllocationSize(string value) => checked(4 + Encoding.UTF8.GetByteCount(value ?? string.Empty));");
            cb.AppendLine("public override void Write(string value, ref BigEndianStream stream) => stream.WriteString(value ?? string.Empty);");
            cb.AppendLine("public override string Read(ref BigEndianStream stream) => stream.ReadString();");
        }
        cb.AppendLine();

        // ByteArray
        using (cb.Block("internal sealed partial class FfiConverterByteArray : FfiConverterRustBuffer<byte[]>"))
        {
            BufferConverterMembers(cb, "FfiConverterByteArray");
            cb.AppendLine("public override int AllocationSize(byte[] value) => checked(4 + (value?.Length ?? 0));");
            using (cb.Block("public override void Write(byte[] value, ref BigEndianStream stream)"))
            {
                using (cb.Block("if (value == null)"))
                {
                    cb.AppendLine("stream.WriteInt32(0);");
                    cb.AppendLine("return;");
                }
                cb.AppendLine("stream.WriteInt32(value.Length);");
                cb.AppendLine("stream.WriteBytes(value);");
            }
            using (cb.Block("public override byte[] Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("int length = stream.ReadInt32();");
                cb.AppendLine("return stream.ReadBytes(length);");
            }
        }
        cb.AppendLine();

        // Timestamp
        using (cb.Block("internal sealed partial class FfiConverterTimestamp : FfiConverterRustBuffer<DateTimeOffset>"))
        {
            BufferConverterMembers(cb, "FfiConverterTimestamp");
            cb.AppendLine("public override int AllocationSize(DateTimeOffset value) => 12;");
            using (cb.Block("public override void Write(DateTimeOffset value, ref BigEndianStream stream)"))
            {
                cb.AppendLine("long seconds = value.ToUnixTimeSeconds();");
                cb.AppendLine("uint nanos = (uint)((value.Ticks % TimeSpan.TicksPerSecond) * 100);");
                cb.AppendLine("stream.WriteInt64(seconds);");
                cb.AppendLine("stream.WriteUInt32(nanos);");
            }
            using (cb.Block("public override DateTimeOffset Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("long seconds = stream.ReadInt64();");
                cb.AppendLine("uint nanos = stream.ReadUInt32();");
                cb.AppendLine("return new DateTimeOffset(DateTimeOffset.UnixEpoch.Ticks + seconds * TimeSpan.TicksPerSecond + (long)(nanos / 100), TimeSpan.Zero);");
            }
        }
        cb.AppendLine();

        // Duration
        using (cb.Block("internal sealed partial class FfiConverterDuration : FfiConverterRustBuffer<TimeSpan>"))
        {
            BufferConverterMembers(cb, "FfiConverterDuration");
            cb.AppendLine("public override int AllocationSize(TimeSpan value) => 12;");
            using (cb.Block("public override void Write(TimeSpan value, ref BigEndianStream stream)"))
            {
                cb.AppendLine("ulong seconds = (ulong)(value.Ticks / TimeSpan.TicksPerSecond);");
                cb.AppendLine("uint nanos = (uint)((value.Ticks % TimeSpan.TicksPerSecond) * 100);");
                cb.AppendLine("stream.WriteUInt64(seconds);");
                cb.AppendLine("stream.WriteUInt32(nanos);");
            }
            using (cb.Block("public override TimeSpan Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("ulong seconds = stream.ReadUInt64();");
                cb.AppendLine("uint nanos = stream.ReadUInt32();");
                cb.AppendLine("long ticks = (long)seconds * TimeSpan.TicksPerSecond + (nanos / 100);");
                cb.AppendLine("return new TimeSpan(ticks);");
            }
        }
        cb.AppendLine();
    }
}
