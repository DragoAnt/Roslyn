using System.Diagnostics;

namespace DragoAnt.Roslyn.Testing;

internal static class DotNetEnvironment
{
    private static readonly string[] OfTheTestRun =
        ["MSBuild", "DOTNET_HOST_PATH", "NUGET_", "TESTINGPLATFORM", "CORECLR_", "COR_", "MicrosoftInstrumentationEngine"];

    /// <summary>
    /// Takes the state of the build and the coverage profiler of the running test out of the environment of the new process, so that its build is one of its own
    /// and its compiler is not measured.
    /// </summary>
    public static void Clean(ProcessStartInfo start)
    {
        foreach (var key in start.Environment.Keys.Where(key => OfTheTestRun.Any(begin => key.StartsWith(begin, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            start.Environment.Remove(key);
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        // WHY: with the server of .NET SDK 11, one of several commands at a time ends now and then with exit code 1 and no output on macOS.
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "false";
    }
}
