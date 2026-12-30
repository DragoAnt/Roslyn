using DragoAnt.Roslyn.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Puts code the rule looks at into every file of this repository, or of the folder HUNT_SOURCES names, and runs the rule over it, whole and broken.</summary>
public abstract class RuleHunts<TAnalyzer>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    // WHY: with all assemblies of the test process one file takes seconds.
    private static readonly MetadataReference[] References =
        [.. new[] { "System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Linq", "System.Net.Http", "System.Net.Primitives", "System.Text.RegularExpressions" }
            .Select(name => MetadataReference.CreateFromFile(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, name + ".dll")))];

    private static string Root => Environment.GetEnvironmentVariable("HUNT_SOURCES") is { Length: > 0 } named ? named : Repository.Root;

    public static TheoryData<string> Files() => new(RuleHunt.Files(Root));

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Real_code_and_half_of_it_do_not_break_the_rule(string file)
    {
        var token = TestContext.Current.CancellationToken;
        var source = await File.ReadAllTextAsync(Path.Combine(Root, file), token);
        await RuleHunt.RunAsync(new TAnalyzer(), fix: null, source, Options(file), token);
        await RuleHunt.RunAsync(new TAnalyzer(), fix: null, source, Options(file, Change), token);
        await RuleHunt.RunBrokenAsync(new TAnalyzer(), fix: null, source, Options(file, Change), token);
    }

    [Fact]
    public async Task The_hunt_has_something_to_find()
    {
        var methods = string.Concat(Enumerable.Range(0, 10).Select(number => $"void Add{number}() {{ }}\n"));
        Assert.InRange(await RuleHunt.RunAsync(new TAnalyzer(), fix: null, $"class Cart {{ {methods} }}", Options("Cart.cs", Change), TestContext.Current.CancellationToken), 1, 20);
    }

    private static RuleHuntOptions Options(string file, Func<string, Random, string>? change = null) => new() { File = file, Change = change, References = References };

    [Fact]
    public async Task The_rule_has_a_page_and_a_line_in_the_readme()
    {
        var token = TestContext.Current.CancellationToken;
        var rule = Assert.Single(new TAnalyzer().SupportedDiagnostics);
        Assert.StartsWith($"# {rule.Id}: ", await File.ReadAllTextAsync(Path.Combine(Repository.Root, "docs", "rules", rule.Id + ".md"), token), StringComparison.Ordinal);
        Assert.EndsWith($"/docs/rules/{rule.Id}.md", rule.HelpLinkUri, StringComparison.Ordinal);
        Assert.Contains($"| [{rule.Id}]({rule.HelpLinkUri}) |", await File.ReadAllTextAsync(Path.Combine(Repository.Root, "src", "DragoAnt.Analyzers", "package.readme.md"), token), StringComparison.Ordinal);
    }

    protected abstract string Change(string source, Random random);

    /// <summary>Puts one of the statements at the start of up to ten blocks.</summary>
    protected static string InBlocks(string source, Random random, string[] statements) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<BlockSyntax>()
            .Where(block => !block.OpenBraceToken.IsMissing)
            .Select(block => block.OpenBraceToken.Span.End).OrderBy(_ => random.Next()).Take(10).OrderDescending()
            .Aggregate(source, (text, place) => text.Insert(place, statements[random.Next(statements.Length)]));
}

public sealed class SuppressionSaysWhyHunts : RuleHunts<SuppressionSaysWhyAnalyzer>
{
    private static readonly string[] Pragmas =
    [
        "\n#pragma warning disable CA2000\n", "\n#pragma warning disable\n", "\n// WHY: x\n#pragma warning disable CA2000 // Title\n", "\n#pragma warning restore CA2000 // Title\n",
        "\n#pragma warning disable CA2000,\n", "\n#pragma warning disable CA2000 // Title\n", "\n#pragma warning\n", "\n#pragma warning disable CA2000 // the factory owns it\n",
    ];

    protected override string Change(string source, Random random) => InBlocks(source, random, Pragmas);
}

public sealed class SwallowedErrorHunts : RuleHunts<SwallowedErrorAnalyzer>
{
    private static readonly string[] Tries =
    [
        " try { } catch { } ", " try { return; } catch (System.Exception) { return; } ", " try { } catch (System.Exception error) when (error is null) { } ",
        " try { } catch { // why\n } ", " try { Dispose(); } catch { } finally { try { } catch { } } ", " try { } catch (Missing) { throw; } ",
    ];

    protected override string Change(string source, Random random) => InBlocks(source, random, Tries);
}

public sealed class IgnoredResultHunts : RuleHunts<IgnoredResultAnalyzer>
{
    private static readonly string[] Calls =
    [
        " new System.Net.Http.HttpClient().GetAsync(\"/\"); ", " System.Text.RegularExpressions.Regex.Match(\"a\", \"b\"); ", " _ = System.Text.RegularExpressions.Regex.Match(\"a\", \"b\"); ",
        " Missing(5); ", " Missing?.Run().Run(); ", " (await Missing()).Run(); ",
    ];

    protected override string Change(string source, Random random) => InBlocks(source, random, Calls);
}

public sealed class ExceptionSaysWhatHunts : RuleHunts<ExceptionSaysWhatAnalyzer>
{
    private static readonly string[] Throws =
    [
        " if (true) { throw new System.InvalidOperationException(); } ", " if (true) { throw new System.Exception(\"\"); } ", " if (true) { throw new Missing(); } ",
        " if (true) { throw new(); } ", " if (true) { throw; } ", " var x = 5 > 4 ? 1 : throw new System.FormatException(null); ",
    ];

    protected override string Change(string source, Random random) => InBlocks(source, random, Throws);
}
