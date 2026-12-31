using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Builds the rule and the test that <c>docs/write-a-rule.md</c> shows, and runs that test. The article shows the core of the same rule.</summary>
public sealed partial class ArticleTests
{
    private const string TestProject = "global using System; global using System.Threading.Tasks; global using Xunit;";

    [Fact]
    public async Task The_core_in_the_article_is_the_one_of_the_complete_rule()
    {
        var core = Assert.Single(await BlocksAsync("rules-for-agents.md"), code => code.Contains("void Check(", StringComparison.Ordinal));
        var rule = Assert.Single(await BlocksAsync("write-a-rule.md"), code => code.Contains("void Check(", StringComparison.Ordinal));

        Assert.Contains(WithoutIndentation(core), WithoutIndentation(rule), StringComparison.Ordinal);

        static string WithoutIndentation(string code) => string.Join('\n', code.Split('\n').Select(line => line.Trim()));
    }

    [Fact]
    public async Task The_complete_rule_passes_its_test_and_has_the_limits_that_the_page_names()
    {
        var token = TestContext.Current.CancellationToken;
        var blocks = await BlocksAsync("write-a-rule.md");
        Assert.Equal(2, blocks.Count);

        var shared = Directory.GetFiles(Path.Combine(Repository.Root, "src", "DragoAnt.Roslyn.Shared.Sources", "src", "Common"), "*.cs").Select(File.ReadAllText);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        using var built = new MemoryStream();
        var result = CSharpCompilation
            .Create("Article", [.. shared.Concat(blocks).Append(TestProject).Select(code => CSharpSyntaxTree.ParseText(code, cancellationToken: token))], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(built, cancellationToken: token);
        Assert.Empty(result.Diagnostics.Where(one => one.Severity == DiagnosticSeverity.Error));

        var test = Assembly.Load(built.ToArray()).GetTypes().SelectMany(type => type.GetMethods()).Single(method => method.IsDefined(typeof(InlineDataAttribute)));
        object?[][] limits =
        [
            ["const int Wait = 500; await Task.Delay(Wait);", 0],
            ["await Task.Delay(5 * 100);", 0],
            ["await Task.Delay(System.TimeSpan.FromSeconds(1));", 0],
            ["for (var turn = 0; turn < 1; turn++) await Task.Delay(500);", 0],
        ];
        foreach (var row in test.GetCustomAttributes<InlineDataAttribute>().Select(row => row.Data).Concat(limits))
        {
            await (Task)test.Invoke(Activator.CreateInstance(test.DeclaringType!), row)!;
        }
    }

    private static async Task<List<string>> BlocksAsync(string page) =>
        [.. Fence().Matches(await File.ReadAllTextAsync(Path.Combine(Repository.Root, "docs", page), TestContext.Current.CancellationToken)).Select(match => match.Groups[1].Value)];

    [GeneratedRegex(@"```csharp\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Fence();
}
