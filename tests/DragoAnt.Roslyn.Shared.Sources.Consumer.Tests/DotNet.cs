using System.Diagnostics;
using System.Text;
using DragoAnt.Roslyn.Testing;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

public sealed record DotNetResult(string Command, int ExitCode, string Output)
{
    public DotNetResult EnsureSuccess() =>
        ExitCode == 0 ? this : throw new InvalidOperationException($"'dotnet {Command}' exited with {ExitCode}:\n{Output}");
}

internal static class DotNet
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Runs the dotnet CLI in <paramref name="workingDirectory"/> without the MSBuild state and the coverage profiler
    /// of the test host's own run, so the fixture's compiler is not instrumented into the repository's coverage.
    /// </summary>
    public static async Task<DotNetResult> RunAsync(string workingDirectory, CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        DotNetEnvironment.Clean(start);

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start.EndsWithThisProcess() };
        process.OutputDataReceived += (_, e) => Append(output, e.Data);
        process.ErrorDataReceived += (_, e) => Append(output, e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        lock (output)
        {
            return new DotNetResult(string.Join(' ', arguments), process.ExitCode, output.ToString());
        }
    }

    private static void Append(StringBuilder output, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (output)
        {
            output.AppendLine(line);
        }
    }
}
