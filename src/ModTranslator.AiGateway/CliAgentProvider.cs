using System.Diagnostics;

namespace ModTranslator.AiGateway;

/// <summary>
/// Executes local or external AI CLI tools (e.g., <c>ollama</c>, <c>gemini</c>, <c>claude</c>, <c>codex</c>,
/// <c>llm</c>, or custom scripts) via non-interactive UTF-8 subprocess pipes.
/// </summary>
public sealed class CliAgentProvider
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    #region Public Inference Call

    /// <summary>
    /// Runs one translation batch against the configured CLI command, passing the prompt via <c>stdin</c>.
    /// </summary>
    public async Task<AiProviderCallResult> TranslateBatchAsync(
        AiBatchRequest config,
        string systemPrompt,
        string userPrompt,
        CancellationToken ct)
    {
        string command = string.IsNullOrWhiteSpace(config.CliCommand) ? "ollama" : config.CliCommand.Trim();
        List<string> args = BuildCliArguments(config.CliArgsTemplate, config.ModelId);
        string combinedPrompt = $"{systemPrompt}\n\nINPUT UNITS JSON:\n{userPrompt}\n\nRespond ONLY with JSON matching {{\"translations\":[{{\"unit_id\":123,\"translated_text\":\"...\",\"notes\":\"\"}}]}}.";

        ProcessStartInfo psi = ProcessLaunchHelper.CreateRedirectedStartInfo(command, args);
        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start CLI executable: {command}");

        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(DefaultTimeout);

        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

        await WritePromptSafeAsync(proc, combinedPrompt, timeoutCts.Token);

        await WaitForExitSafeAsync(proc, timeoutCts.Token);
        string stdout = await stdoutTask;
        string stderr = await stderrTask;

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"CLI '{command}' exited with code {proc.ExitCode}: {stderr.Trim()}");

        IReadOnlyList<AiStructuredTranslationItem> items = StructuredJsonExtractor.ExtractItems(stdout);
        return new AiProviderCallResult(items, EstimateTokens(combinedPrompt), EstimateTokens(stdout));
    }

    #endregion

    #region Helpers

    private static List<string> BuildCliArguments(string? template, string modelId)
    {
        List<string> tokens = ProcessLaunchHelper.TokenizeArguments(template);
        return tokens.Select(t => t.Replace("{model}", modelId, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Writes the prompt to the child's stdin. A CLI that never reads stdin (or exits early) closes the pipe,
    /// which surfaces as an <see cref="IOException"/>; that is not an error as long as the exit code and stdout are valid.
    /// </summary>
    private static async Task WritePromptSafeAsync(Process proc, string prompt, CancellationToken ct)
    {
        try
        {
            await proc.StandardInput.WriteLineAsync(prompt.AsMemory(), ct);
            proc.StandardInput.Close();
        }
        catch (IOException)
        {
            // Broken pipe: the process stopped reading stdin; its exit code and output decide the result.
        }
    }

    private static async Task WaitForExitSafeAsync(Process proc, CancellationToken ct)
    {
        try
        {
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore cleanup error */ }
            throw;
        }
    }

    private static int EstimateTokens(string text) => Math.Max(1, text.Length / 4);

    #endregion
}
