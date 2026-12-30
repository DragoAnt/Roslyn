using System.Diagnostics;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

/// <summary>Starts a program that ends when this process ends, also when this process is killed.</summary>
internal static class ChildProcess
{
    // WHY: macOS can't tie a child to its parent. The shell waits on a pipe that closes when the parent is gone, however it went.
    // Its own error output closes before it stops the guard: the shell of macOS reports that, into the output of the program.
    private const string EndWithParent = """
        exec 3<&0
        "$@" </dev/null 3<&- &
        child=$!
        (read -r _ <&3; kill -9 "$child") >/dev/null 2>&1 &
        guard=$!
        exec 3<&-
        wait "$child"
        code=$?
        exec 2>/dev/null
        kill "$guard"
        exit "$code"
        """;

    /// <summary>Changes <paramref name="start"/>, which passes its arguments as a list and reads nothing from its input.</summary>
    public static ProcessStartInfo EndsWithThisProcess(this ProcessStartInfo start)
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            start.KillOnParentExit = true;
            return start;
        }

        string[] command = ["-c", EndWithParent, "sh", start.FileName, .. start.ArgumentList];
        start.FileName = "/bin/sh";
        start.ArgumentList.Clear();
        foreach (var argument in command)
        {
            start.ArgumentList.Add(argument);
        }

        start.RedirectStandardInput = true;
        return start;
    }
}
