using System.ComponentModel;
using System.Diagnostics;

namespace Jmac.Desktop.Infrastructure;

/// <summary>
/// Stops a program with its children, also when one of them ends by itself at the same moment (the same rule as the API's
/// own, which this app cannot reference).
/// </summary>
internal static class ProcessTree
{
    /// <summary>Ends the program and its children; a seam, because the failure of one child cannot be provoked reliably.</summary>
    public static readonly Action<Process> KillAll = static process => process.Kill(entireProcessTree: true);

    public static void Kill(Process process, Action<Process> killTree, TimeSpan exitTimeout)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(killTree);
        Kill(() => process.HasExited, () => killTree(process), () => process.WaitForExit(exitTimeout));
    }

    /// <summary>
    /// The steps of stopping. Killing a tree reports the children it could not kill only after it tried all of them (one
    /// <see cref="AggregateException"/>), so the program itself is still waited for: its files are free only once it is gone.
    /// </summary>
    internal static void Kill(Func<bool> hasExited, Action killTree, Action waitForExit)
    {
        try
        {
            if (hasExited())
            {
                return;
            }

            try
            {
                killTree();
            }
            catch (AggregateException failures) when (failures.Flatten().InnerExceptions.All(IsGone))
            {
                // A child ended before its turn, or the system is already ending it.
            }

            waitForExit();
        }
        catch (Exception failure) when (IsGone(failure))
        {
            // Already gone.
        }
    }

    private static bool IsGone(Exception failure) => failure is InvalidOperationException or Win32Exception;
}
