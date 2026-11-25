using System.ComponentModel;
using System.Diagnostics;
using Jmac.Api.Pdf;

namespace Jmac.Api.IntegrationTests;

/// <summary>Stopping the PDF browser: a process of its tree that ends at the same moment is not a failure.</summary>
public sealed class ProcessTreeTests
{
    private readonly List<string> _steps = [];

    private void Kill(Exception? failure = null, bool exited = false, Exception? waitFailure = null) => ProcessTree.Kill(
        () => exited,
        () => Step("kill", failure),
        () => Step("wait", waitFailure));

    private void Step(string name, Exception? failure)
    {
        _steps.Add(name);
        if (failure is not null)
        {
            throw failure;
        }
    }

    [Fact]
    public void Children_that_cannot_be_killed_are_no_failure_and_the_program_is_still_waited_for()
    {
        // As Process.Kill(entireProcessTree: true) reports it.
        Kill(new AggregateException("Not all processes in the process tree could be terminated.", new Win32Exception(5), new InvalidOperationException("gone")));

        Assert.Equal(["kill", "wait"], _steps);
    }

    [Fact]
    public void Nested_failures_are_looked_into()
    {
        Kill(new AggregateException(new AggregateException(new Win32Exception(5))));

        Assert.Equal(["kill", "wait"], _steps);
    }

    [Fact]
    public void Any_other_failure_is_reported()
    {
        var failure = new AggregateException(new Win32Exception(5), new NotSupportedException("x"));

        Assert.Same(failure, Assert.Throws<AggregateException>(() => Kill(failure)));
        Assert.Throws<NotSupportedException>(() => Kill(new NotSupportedException("x")));
    }

    [Fact]
    public void A_program_that_ends_meanwhile_is_no_failure()
    {
        Kill(new InvalidOperationException("No process is associated with this object."));
        Kill(new Win32Exception(5));
        Kill(waitFailure: new Win32Exception(5));

        Assert.Equal(["kill", "kill", "kill", "wait"], _steps);
    }

    [Fact]
    public void A_program_that_has_ended_is_left_alone()
    {
        Kill(exited: true);

        Assert.Empty(_steps);
    }

    [Fact]
    public async Task A_real_program_and_its_child_are_stopped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses the Windows command line.");
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;

        // The child has started once it writes.
        Assert.NotNull(await parent.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken));
        ProcessTree.Kill(parent);

        Assert.True(parent.HasExited);

        // The output ends only when the child, which shares it, is gone too.
        await parent.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        ProcessTree.Kill(parent);
    }
}
