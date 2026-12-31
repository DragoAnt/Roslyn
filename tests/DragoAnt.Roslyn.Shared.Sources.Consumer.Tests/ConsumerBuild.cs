using System.Globalization;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

/// <summary>
/// Packs <c>DragoAnt.Roslyn.Shared.Sources</c> from this checkout into a local feed, then builds the fixture under
/// <c>Consumer/</c> in a temporary folder: a code fix, an analyzer package carrying it, a generator package and an app
/// that references both packages. Everything it writes stays in that folder, which is deleted afterwards.
/// </summary>
public sealed class ConsumerBuild : IAsyncLifetime
{
    private const string OldestSdk = """{ "sdk": { "version": "10.0.100", "rollForward": "latestPatch" } }""";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "dragoant-roslyn-consumer", Guid.NewGuid().ToString("N")[..12]);

    public string SharedVersion { get; } = "1.0.0-consumer." + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    public string Feed => Path.Combine(Root, "feed");

    public string Consumer => Path.Combine(Root, "consumer");

    public string Packages => Path.Combine(Root, "packages");

    public DotNetResult SharedPack { get; private set; } = null!;

    public DotNetResult AnalyzersPack { get; private set; } = null!;

    public DotNetResult CodeFixBuild { get; private set; } = null!;

    public DotNetResult AnalyzerPack { get; private set; } = null!;

    public DotNetResult GeneratorPack { get; private set; } = null!;

    public DotNetResult AppBuild { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Root);
        CopyDirectory(Path.Combine(AppContext.BaseDirectory, "Consumer"), Consumer);
        File.Copy(Path.Combine(RepositoryRoot, "global.json"), Path.Combine(Root, "global.json"));
        await File.WriteAllTextAsync(Path.Combine(Root, ".editorconfig"), "root = true\n", cancellationToken);

        SharedPack = (await PackAsync("DragoAnt.Roslyn.Shared.Sources", cancellationToken)).EnsureSuccess();
        AnalyzersPack = (await PackAsync("DragoAnt.Analyzers", cancellationToken)).EnsureSuccess();

        CodeFixBuild = (await Consume(cancellationToken, "build", "Contoso.Rules.CodeFixes")).EnsureSuccess();
        AnalyzerPack = (await Consume(cancellationToken, "pack", "Contoso.Rules.Analyzers")).EnsureSuccess();
        GeneratorPack = (await Consume(cancellationToken, "pack", "Contoso.Rules.Generators")).EnsureSuccess();
        AppBuild = (await Consume(cancellationToken, "build", "Contoso.App")).EnsureSuccess();
    }

    /// <summary>Builds <paramref name="project"/> with the oldest .NET 10 SDK on this computer.</summary>
    public async Task<DotNetResult> BuildOnOldestSdkAsync(string project, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Consumer, project);
        await File.WriteAllTextAsync(Path.Combine(folder, "global.json"), OldestSdk, cancellationToken);
        return await DotNet.RunAsync(folder, cancellationToken, ConsumeArguments("build", project + ".csproj", ["--no-incremental"]));
    }

    /// <summary>Makes a folder with nothing of this repository in it, for the oldest .NET 10 SDK. Our packages come from this checkout, with <see cref="SharedVersion"/>.</summary>
    public async Task<string> CreateEmptyFolderAsync(CancellationToken cancellationToken)
    {
        (await PackAsync("DragoAnt.Roslyn.Testing", cancellationToken)).EnsureSuccess();

        var folder = Path.Combine(Root, "empty");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "global.json"), OldestSdk, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "nuget.config"), $"""
            <configuration>
              <config>
                <add key="globalPackagesFolder" value="{Packages}" />
              </config>
              <fallbackPackageFolders>
                <add key="global" value="{GlobalPackagesFolder}" />
              </fallbackPackageFolders>
              <packageSources>
                <clear />
                <add key="local" value="{Feed}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="local">
                  <package pattern="DragoAnt.*" />
                </packageSource>
                <packageSource key="nuget.org">
                  <package pattern="*" />
                </packageSource>
              </packageSourceMapping>
            </configuration>
            """, cancellationToken);
        return folder;
    }

    private Task<DotNetResult> PackAsync(string project, CancellationToken cancellationToken) =>
        DotNet.RunAsync(RepositoryRoot, cancellationToken,
            "pack", Path.Combine(RepositoryRoot, "src", project, project + ".csproj"),
            "-c", "Release", "-o", Feed, "--artifacts-path", Path.Combine(Root, "artifacts"),
            $"-p:Version={SharedVersion}", "--disable-build-servers", "-nologo");

    public Task<DotNetResult> Consume(CancellationToken cancellationToken, string command, string project, params string[] extra) =>
        DotNet.RunAsync(Consumer, cancellationToken, ConsumeArguments(command, project, extra));

    private string[] ConsumeArguments(string command, string project, string[] extra) =>
        [
            command, project, "-nologo",
            .. command == "msbuild" ? ["-p:Configuration=Release", "-nodeReuse:false"] : new[] { "-c", "Release", "--disable-build-servers" },
            $"-p:DragoAntRoslynSharedSourcesVersion={SharedVersion}",
            $"-p:RestorePackagesPath={Packages}",
            $"-p:RestoreAdditionalProjectFallbackFolders={GlobalPackagesFolder}",
            .. extra,
        ];

    public string Output(string project) =>
        Path.Combine(Consumer, project, "bin", "Release", "netstandard2.0", project + ".dll");

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return ValueTask.CompletedTask;
    }

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string GlobalPackagesFolder { get; } =
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } configured
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DragoAnt.Roslyn.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"DragoAnt.Roslyn.slnx not found above {AppContext.BaseDirectory}");
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }
}
