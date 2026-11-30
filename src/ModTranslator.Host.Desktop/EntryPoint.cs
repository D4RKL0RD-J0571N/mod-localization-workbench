using System.Runtime.InteropServices;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Custom entry point routing CLI and MCP <c>stdio</c> commands BEFORE WPF <see cref="System.Windows.Application"/>
/// or its <c>Dispatcher</c> is ever instantiated, preventing WinExe stdio hangs and Dispatcher crashes.
/// </summary>
public static class EntryPoint
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && ModTranslator.Cli.Program.IsCliCommand(args[0]))
        {
            bool isMcpServe = args[0].Equals("mcp-serve", StringComparison.OrdinalIgnoreCase);
            if (!isMcpServe && !Console.IsInputRedirected && !Console.IsOutputRedirected && !Console.IsErrorRedirected)
                _ = AttachConsole(AttachParentProcess);

            int exitCode = ModTranslator.Cli.Program.RunCli(args);
            Console.Out.Flush();
            Console.Error.Flush();
            return exitCode;
        }

        App app = new();
        app.InitializeComponent();
        return app.Run();
    }
}
