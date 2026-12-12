using System;
using System.Text;

namespace UniFFISharp.Generator.Codegen;

internal static class Documentation
{
    // Match every C# line terminator so all metadata stays inside the comment.
    private static readonly string[] NewLines = ["\r\n", "\r", "\n", "\u0085", "\u2028", "\u2029"];

    internal static void Append(StringBuilder output, string indent, string? text, string? parameter = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string tag = parameter == null ? "summary" : "param";
        output.Append(indent).Append("/// <").Append(tag);
        if (parameter != null) output.Append(" name=\"").Append(parameter).Append('"');
        output.AppendLine(">");
        foreach (var line in text!.Trim().Split(NewLines, StringSplitOptions.None))
            output.Append(indent).Append("/// ").AppendLine(line.TrimEnd());
        output.Append(indent).Append("/// </").Append(tag).AppendLine(">");
    }
}
