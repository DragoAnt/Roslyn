using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Builds the rule and the test that <c>docs/rules-for-agents.md</c> shows, and runs that test.</summary>
public sealed partial class ArticleTests
{
    private const string TestProject = "global using System; global using System.Threading.Tasks; global using Xunit;";

    [Fact]
    public async Task The_rule_in_the_article_passes_its_test()
    {
        var token = TestContext.Current.CancellationToken;
        var article = await File.ReadAllTextAsync(Path.Combine(Repository.Root, "docs", "rules-for-agents.md"), token);
        var blocks = Fence().Matches(article).Select(match => match.Groups[1].Value).Where(code => code.Contains("public sealed class", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, blocks.Count);

        var shared = Directory.GetFiles(Path.Combine(Repository.Root, "src", "DragoAnt.Roslyn.Shared.Sources", "src", "Common"), "*.cs").Select(File.ReadAllText);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        using var built = new MemoryStream();
        var result = CSharpCompilation
            .Create("Article", [.. shared.Concat(blocks).Append(TestProject).Select(code => CSharpSyntaxTree.ParseText(code, cancellationToken: token))], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(built, cancellationToken: token);
        Assert.Empty(result.Diagnostics.Where(one => one.Severity == DiagnosticSeverity.Error));

        var test = Assembly.Load(built.ToArray()).GetTypes().SelectMany(type => type.GetMethods()).Single(method => method.IsDefined(typeof(InlineDataAttribute)));
        foreach (var row in test.GetCustomAttributes<InlineDataAttribute>())
        {
            await (Task)test.Invoke(Activator.CreateInstance(test.DeclaringType!), row.Data)!;
        }
    }

    [GeneratedRegex(@"```csharp\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Fence();
}
