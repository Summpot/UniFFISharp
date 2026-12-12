namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void EmitAsyncEnumerator(CSharpCodeBuilder cb, string itemType, string nextMethod)
    {
        cb.AppendLine("/// <summary>");
        cb.AppendLine($"/// Returns an async enumerator that iterates through the {itemType} stream.");
        cb.AppendLine("/// </summary>");
        cb.AppendLine("/// <param name=\"cancellationToken\">A token that may be used to cancel the read operation.</param>");
        cb.AppendLine("[SkipLocalsInit]");
        using (cb.Block($"public async IAsyncEnumerator<{itemType}> GetAsyncEnumerator(CancellationToken cancellationToken = default)"))
        {
            using (cb.Block("while (!cancellationToken.IsCancellationRequested)"))
            {
                cb.AppendLine($"var item = await {nextMethod}ValueTask(cancellationToken).ConfigureAwait(false);");
                cb.AppendLine("if (item is not { } current) yield break;");
                cb.AppendLine("yield return current;");
            }
            cb.AppendLine();
            cb.AppendLine("cancellationToken.ThrowIfCancellationRequested();");
        }
        cb.AppendLine();
    }
}
