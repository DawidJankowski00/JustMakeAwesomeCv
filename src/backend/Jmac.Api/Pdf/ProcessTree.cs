using System.ComponentModel;
using System.Diagnostics;

namespace Jmac.Api.Pdf;

/// <summary>Stops a program with its children, also when one of them ends by itself at the same moment.</summary>
internal static class ProcessTree
{
    public static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    public static void Kill(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        Kill(() => process.HasExited, () => process.Kill(entireProcessTree: true), () => process.WaitForExit(ExitTimeout));
    }

    /// <summary>
    /// The steps of stopping, apart from the process so a failing one can be tested. Killing a tree reports the children it
    /// could not kill only after it tried all of them (one <see cref="AggregateException"/>), so the program itself is still
    /// waited for: its files are free only once it is gone.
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
