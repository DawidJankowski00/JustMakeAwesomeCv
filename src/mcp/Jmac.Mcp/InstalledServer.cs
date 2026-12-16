using System.ComponentModel;
using System.Diagnostics;
using Jmac.Desktop.Infrastructure.Mcp;

namespace Jmac.Mcp;

/// <summary>
/// Claude Desktop keeps its own copy of the server inside the extension, and no app update reaches it. That copy starts the
/// server the desktop app keeps up to date and gives it the whole conversation: both share stdin, stdout and stderr.
/// </summary>
internal static class InstalledServer
{
    /// <summary>
    /// Runs the installed server until it ends and returns its exit code; null when there is none or it does not start, and
    /// the copy in the extension answers itself.
    /// </summary>
    public static async Task<int?> RunAsync(string dataDirectory)
    {
        var installed = McpServerSetup.InstalledServer(dataDirectory);
        if (!File.Exists(installed))
        {
            await Console.Error.WriteLineAsync($"No installed server in {installed}; this copy from the extension is used. Open the JustMakeAwsomeCv desktop app to install it again.");
            return null;
        }

        try
        {
            // Nothing is redirected, so the installed server talks to Claude directly. When Claude closes the connection or
            // ends this process, its input ends and it stops by itself. Without --extension it never starts another one.
            using var server = Process.Start(new ProcessStartInfo(installed) { ArgumentList = { "--data-dir", dataDirectory }, UseShellExecute = false });
            if (server is null)
            {
                return null;
            }

            await server.WaitForExitAsync();
            return server.ExitCode;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            await Console.Error.WriteLineAsync($"The installed server {installed} did not start ({exception.Message}); this copy from the extension is used.");
            return null;
        }
    }
}
