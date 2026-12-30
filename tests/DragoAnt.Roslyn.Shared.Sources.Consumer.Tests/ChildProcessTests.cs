using System.Diagnostics;
using System.Globalization;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

public sealed class ChildProcessTests
{
    [Fact]
    public async Task The_child_ends_when_its_parent_is_killed()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("dragoant-child-").FullName;
        var id = Path.Combine(folder, "id");
        var beat = Path.Combine(folder, "beat");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ChildProcess.cs"), Path.Combine(folder, "ChildProcess.cs"));
        await File.WriteAllTextAsync(Path.Combine(folder, "parent.cs"), """
            #:include ChildProcess.cs
            #:property PublishAot=false
            using System.Diagnostics;
            using DragoAnt.Roslyn.Shared.Consumer.Tests;

            File.WriteAllText(args[0], Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var start = new ProcessStartInfo(args[1]) { UseShellExecute = false };
            foreach (var argument in args[2..]) { start.ArgumentList.Add(argument); }
            using var child = Process.Start(start.EndsWithThisProcess())!;
            child.WaitForExit();
            """, cancel);
        string[] child = OperatingSystem.IsWindows()
            ? ["powershell", "-NoProfile", "-Command", $"while ($true) {{ [IO.File]::AppendAllText('{beat}', 'x'); Start-Sleep -Milliseconds 200 }}"]
            : ["sh", "-c", $"while :; do printf x >> '{beat}'; sleep 0.2; done"];
        using var run = Process.Start(new ProcessStartInfo("dotnet", ["run", "--file", Path.Combine(folder, "parent.cs"), "--", id, .. child]) { UseShellExecute = false })!;
        try
        {
            await Until(() => File.Exists(beat), TimeSpan.FromMinutes(2), cancel);
            using (var parent = Process.GetProcessById(int.Parse(await File.ReadAllTextAsync(id, cancel), CultureInfo.InvariantCulture)))
            {
                parent.Kill();
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancel);
            var length = new FileInfo(beat).Length;
            await Task.Delay(TimeSpan.FromSeconds(2), cancel);
            new FileInfo(beat).Length.Should().Be(length, "the child writes every 200 ms as long as it lives");
        }
        finally
        {
            // WHY: after a failure before the kill the parent and its child still run.
            run.Kill(entireProcessTree: true);
            await run.WaitForExitAsync(CancellationToken.None);
        }

        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task Nothing_is_added_to_the_output_of_a_program()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS starts a program through a shell.");
        var cancel = TestContext.Current.CancellationToken;
        for (var run = 0; run < 100; run++)
        {
            using var program = Process.Start(new ProcessStartInfo("true") { UseShellExecute = false, RedirectStandardError = true }.EndsWithThisProcess())!;
            (await program.StandardError.ReadToEndAsync(cancel)).Should().BeEmpty();
            await program.WaitForExitAsync(cancel);
        }
    }

    private static async Task Until(Func<bool> done, TimeSpan limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        while (!done())
        {
            await Task.Delay(100, timeout.Token);
        }
    }
}
