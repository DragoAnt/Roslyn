using System.Text.RegularExpressions;

namespace DragoAnt.Roslyn.Shared.Consumer.Tests;

/// <summary>
/// Follows <c>docs/write-a-rule.md</c> in an empty folder: writes every file that the page names, runs every command it shows
/// and builds a test project that has the rule. Only the version of our packages is another one, because they come from this checkout.
/// </summary>
[Collection(nameof(ConsumerBuild))]
public sealed partial class WriteARulePageTests(ConsumerBuild build)
{
    [Fact]
    public async Task ThePage_CanBeFollowed_FromAnEmptyFolder()
    {
        var token = TestContext.Current.CancellationToken;
        var page = (await File.ReadAllTextAsync(Path.Combine(ConsumerBuild.RepositoryRoot, "docs", "write-a-rule.md"), token)).ReplaceLineEndings("\n");
        var folder = await build.CreateEmptyFolderAsync(token);

        var files = NamedFile().Matches(page);
        files.Should().HaveCount(4);
        foreach (Match file in files)
        {
            await Write(file.Groups["path"].Value, OurVersion().Replace(file.Groups["code"].Value, "${before}" + build.SharedVersion));
        }

        var switchOn = Assert.Single(AnalyzerReference().Matches(page)).Value;
        await Write("tests/Orders.Tests/Orders.Tests.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup>{switchOn}</ItemGroup>
            </Project>
            """);
        await Write("tests/Orders.Tests/OrderTests.cs", """
            using System.Threading.Tasks;

            public class OrderTests { public async Task Ships() => await Task.Delay(500); }
            """);

        var commands = Command().Matches(page).Select(command => command.Groups[1].Value).ToList();
        commands.Should().HaveCount(2);
        var (test, format) = (commands[0], commands[1]);

        (await Run(test)).EnsureSuccess().Output.Should().MatchRegex(@"Total: 4\b.*Failed: 0\b").And.NotContain("warning");
        (await Run("dotnet build tests/Orders.Tests")).EnsureSuccess().Output.Should().Contain("warning TEAM001: This test waits 500 ms");
        (await Run(format)).EnsureSuccess().Output.Should().Contain(Assert.Single(Printed().Matches(page)).Groups[1].Value);

        await File.WriteAllTextAsync(Path.Combine(folder, ".editorconfig"), Assert.Single(Severity().Matches(page)).Groups[1].Value, token);
        var asError = await Run("dotnet build tests/Orders.Tests");
        asError.ExitCode.Should().Be(1);
        asError.Output.Should().Contain("error TEAM001: This test waits 500 ms");

        Task<DotNetResult> Run(string command) => DotNet.RunAsync(folder, token, command.Split(' ')[1..]);

        async Task Write(string path, string content)
        {
            var target = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, content, token);
        }
    }

    [GeneratedRegex(@"^`(?<path>[^`\n]+\.(cs|csproj))`[^\n]*\n\n```\w+\n(?<code>.*?)^```$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex NamedFile();

    [GeneratedRegex(@"(?<before>Include=""DragoAnt\.[^""]+"" Version="")[^""]+")]
    private static partial Regex OurVersion();

    [GeneratedRegex(@"^<ProjectReference [^\n]*OutputItemType=""Analyzer""[^\n]*/>$", RegexOptions.Multiline)]
    private static partial Regex AnalyzerReference();

    [GeneratedRegex(@"^```sh\n([^\n]+)\n```$", RegexOptions.Multiline)]
    private static partial Regex Command();

    [GeneratedRegex(@"^```text\n([^\n]+)\n```$", RegexOptions.Multiline)]
    private static partial Regex Printed();

    [GeneratedRegex(@"^```ini\n(.*?)^```$", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Severity();
}

/// <summary>One build for all the tests that need it.</summary>
[CollectionDefinition(nameof(ConsumerBuild))]
public sealed class ConsumerBuildCollection : ICollectionFixture<ConsumerBuild>;
