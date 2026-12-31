using System.Diagnostics;

namespace DragoAnt.Roslyn.Testing;

/// <summary>
/// A folder for a real <c>dotnet build</c> in a test, for a package with MSBuild files. It lies in the temporary folder of the system, its build gets nothing from
/// the folders above it, and it is deleted at the end.
/// </summary>
public sealed class BuildFolder : IDisposable
{
    /// <summary>Makes the folder.</summary>
    public BuildFolder()
    {
        Write("Directory.Build.props", "<Project />");
        Write("Directory.Build.targets", "<Project />");
        Write("Directory.Packages.props", "<Project />");
        Write(".editorconfig", "root = true\n");
    }

    /// <summary>The full path of the folder.</summary>
    public string Path { get; } = Directory.CreateTempSubdirectory("roslyn-testing-").FullName;

    /// <summary>How long one command may run. Five minutes without it.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Writes a file, also over one that is there. <paramref name="file"/> starts from the folder.</summary>
    public void Write(string file, string text)
    {
        var path = System.IO.Path.Combine(Path, file);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>Reads a file; <see langword="null"/> when it is not there.</summary>
    public string? Read(string file) => System.IO.Path.Combine(Path, file) is var path && File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Runs <c>dotnet</c> in the folder, for example with <c>["build", "-p:Collect=true"]</c>, and returns everything it printed.</summary>
    /// <exception cref="RoslynTestingException">The exit code is not zero. The message has the output.</exception>
    public async Task<string> DotNetAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo("dotnet", arguments) { WorkingDirectory = Path, RedirectStandardOutput = true, RedirectStandardError = true };
        DotNetEnvironment.Clean(start);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        using var process = Process.Start(start)!;
        try
        {
            var printed = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(timeout.Token), process.StandardError.ReadToEndAsync(timeout.Token)).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var output = string.Concat(printed);
            return process.ExitCode == 0
                ? output
                : throw new RoslynTestingException($"'dotnet {string.Join(' ', start.ArgumentList)}' ended with exit code {process.ExitCode}:\n{output}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RoslynTestingException($"'dotnet {string.Join(' ', start.ArgumentList)}' did not end within {Timeout}.");
        }
        finally
        {
            // WHY: after an exception the build still runs, and it holds the files of the folder.
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>Deletes the folder. A file that a program still holds stays behind.</summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(exception.Message);
        }
    }
}
