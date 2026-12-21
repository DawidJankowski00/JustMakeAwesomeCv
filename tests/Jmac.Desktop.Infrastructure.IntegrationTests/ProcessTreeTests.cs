using System.ComponentModel;
using System.Diagnostics;
using Jmac.Desktop.Infrastructure.Ai;
using Jmac.Desktop.Infrastructure.LocalApi;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>Stopping Claude Code and the local API: a process of the tree that ends at the same moment is not a failure.</summary>
public sealed class ProcessTreeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_program_runner_still_reports_the_time_limit_and_the_cancellation(bool cancelled)
    {
        var stopped = false;
        var runner = new ProcessCliRunner
        {
            KillTree = process =>
            {
                stopped = true;
                KillAndFail(process);
            },
        };
        var folder = Directory.CreateTempSubdirectory("jmac-tree-").FullName;
        try
        {
            var (program, arguments) = OperatingSystem.IsWindows() ? ("ping.exe", new[] { "-n", "60", "127.0.0.1" }) : ("sleep", ["60"]);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            if (cancelled)
            {
                cancel.CancelAfter(TimeSpan.FromSeconds(1));
            }

            var failure = await Record.ExceptionAsync(() =>
                runner.RunAsync(program, arguments, null, folder, TimeSpan.FromSeconds(cancelled ? 60 : 1), cancel.Token));

            Assert.True(stopped);
            Assert.True(cancelled ? failure is OperationCanceledException : failure is TimeoutException, $"{failure}");

            // Its working folder is free.
            Directory.Delete(folder);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Stopping_the_local_api_does_not_fail_and_waits_for_it()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses a Windows command file.");
        var folder = Directory.CreateTempSubdirectory("jmac-tree-").FullName;
        try
        {
            // Stands in for the API: it runs until it is stopped, and has a child.
            var program = Path.Combine(folder, "api.cmd");
            await File.WriteAllTextAsync(program, "@ping -n 60 127.0.0.1", Ct);
            // Longer than the app waits: on a busy machine the program may need more than those 3 seconds to end.
            var launcher = new SystemLocalApiProcessLauncher { KillTree = KillAndFail, ExitTimeout = TimeSpan.FromSeconds(60) };
            await using var process = launcher.Start(new LocalApiLaunchSpec(program, folder, 0, Path.Combine(folder, "logs", "api.log"), null));
            Assert.False(process.HasExited);

            process.KillTree();

            Assert.True(process.HasExited);
            process.KillTree();
        }
        finally
        {
            await DeleteWhenFreeAsync(folder);
        }
    }

    [Fact]
    public async Task A_real_program_and_its_child_are_stopped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses the Windows command line.");
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;

        // The child has started once it writes.
        Assert.NotNull(await parent.StandardOutput.ReadLineAsync(Ct));
        ProcessTree.Kill(parent, ProcessTree.KillAll, TimeSpan.FromSeconds(5));

        Assert.True(parent.HasExited);

        // The output ends only when the child, which shares it, is gone too.
        await parent.StandardOutput.ReadToEndAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    /// <summary>Only the program itself is waited for; its child, ending too, may hold the folder a moment longer.</summary>
    private static async Task DeleteWhenFreeAsync(string folder)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < limit)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken.None);
            }
        }
    }

    /// <summary>The program ends a moment later (it has to be waited for) and a child could not be killed: as Process.Kill(entireProcessTree: true) reports it.</summary>
    private static void KillAndFail(Process process)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None);
            ProcessTree.KillAll(process);
        }, CancellationToken.None);
        throw new AggregateException("Not all processes in the process tree could be terminated.", new Win32Exception(5));
    }
}
