using System.Diagnostics;
using System.Text;

namespace ModTranslator.AiGateway;

/// <summary>
/// Cross-platform process spawning and PATH resolution utilities shared by AI CLI runners,
/// MCP <c>stdio</c> clients, and connection auto-detection.
/// </summary>
public static class ProcessLaunchHelper
{
    #region PATH Resolution & Process Creation

    /// <summary>
    /// Searches <c>PATH</c> for an executable (honoring Windows <c>PATHEXT</c>) and returns its full path, or <c>null</c>.
    /// </summary>
    public static string? ResolveExecutableOnPath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;

        if (Path.IsPathRooted(command) && File.Exists(command))
            return command;

        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? [".EXE", ".CMD", ".BAT"])
            : [""];

        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string? match = ProbeDirectory(dir.Trim(), command, extensions);
            if (match is not null)
                return match;
        }

        return null;
    }

    /// <summary>
    /// Splits a command-line template into discrete argument tokens respecting double/single quotes.
    /// </summary>
    public static List<string> TokenizeArguments(string? rawArgs)
    {
        List<string> tokens = [];
        if (string.IsNullOrWhiteSpace(rawArgs))
            return tokens;

        StringBuilder current = new();
        char? quote = null;
        foreach (char ch in rawArgs)
            AppendTokenChar(ch, ref quote, current, tokens);

        if (current.Length > 0)
            tokens.Add(current.ToString());

        return tokens;
    }

    /// <summary>
    /// Creates a UTF-8 redirected <see cref="ProcessStartInfo"/>, wrapping Windows <c>.cmd</c>/<c>.bat</c> shims safely.
    /// </summary>
    public static ProcessStartInfo CreateRedirectedStartInfo(string command, IEnumerable<string> args)
    {
        string resolved = ResolveExecutableOnPath(command) ?? command;
        bool isBatchShim = OperatingSystem.IsWindows() &&
                           (resolved.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                            resolved.EndsWith(".bat", StringComparison.OrdinalIgnoreCase));

        ProcessStartInfo psi = new()
        {
            FileName = isBatchShim ? "cmd.exe" : resolved,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (isBatchShim)
        {
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add("/s");
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(resolved);
        }

        foreach (string arg in args)
            psi.ArgumentList.Add(arg);

        return psi;
    }

    private static string? ProbeDirectory(string dir, string command, string[] extensions)
    {
        if (!Directory.Exists(dir))
            return null;

        string direct = Path.Combine(dir, command);
        if (File.Exists(direct))
            return direct;

        foreach (string ext in extensions)
        {
            string candidate = Path.Combine(dir, command + ext);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static void AppendTokenChar(char ch, ref char? quote, StringBuilder current, List<string> tokens)
    {
        if (quote is not null)
        {
            if (ch == quote) quote = null;
            else current.Append(ch);
            return;
        }

        if (ch is '"' or '\'') { quote = ch; return; }
        if (char.IsWhiteSpace(ch))
        {
            if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
            return;
        }

        current.Append(ch);
    }

    #endregion
}
