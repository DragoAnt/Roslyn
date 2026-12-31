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

    public static TheoryData<string> Files() => new(RuleHunt.Files(HuntSources.Root));

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Real_code_and_half_of_it_do_not_break_the_rule(string file)
    {
        var token = TestContext.Current.CancellationToken;
        var source = await File.ReadAllTextAsync(Path.Combine(HuntSources.Root, file), token);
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

    protected static RuleHuntOptions Options(string file, Func<string, Random, string>? change = null, bool noNewErrors = false) =>
        new() { File = file, Seed = HuntSources.Seed, Change = change, References = References, NoNewErrors = noNewErrors, AllowFindingsWithoutFix = noNewErrors };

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

public sealed class SortedTextHunts : RuleHunts<SortedTextAnalyzer>
{
    private static readonly string[] Sorts =
    [
        " System.Linq.Enumerable.OrderBy(new[] { \"b\" }, x => x); ", " new System.Collections.Generic.List<string>().Sort(); ", " _ = new System.Collections.Generic.SortedSet<string>(); ",
        " System.Collections.Generic.SortedSet<string> sorted = [\"b\"]; ", " Missing.OrderBy(x => x.Name).ThenBy(); ", " System.Array.Sort<string>(); ", " _ = new System.Collections.Generic.SortedSet<string, Missing>(); ",
        " _ = \"a\".CompareTo(\"b\"); ", " System.Comparison<string> compare = string.Compare; ", " _ = string.Compare(\"a\", \"b\", Missing); ",
    ];

    private static readonly string[] Fixable =
    [
        " _ = System.Linq.Enumerable.OrderBy(new[] { \"b\" }, x => x); ", " new System.Collections.Generic.List<string>().Sort(); ", " System.Array.Sort(new[] { \"b\" }); ",
        " _ = new System.Collections.Generic.SortedSet<string> { \"b\" }; ", " _ = \"a\".CompareTo( /* b */ \"b\" ); ", " _ = string.Compare(null, \"b\"); ",
        " _ = new System.Exception(\"b\")?.Message.CompareTo(\"b\"); ", " _ = \"a\".CompareTo(\"b\".Substring(\"c\".CompareTo(\"d\"))); ", " _ = string.Compare(strB: \"a\", strA: \"b\"); ",
        " new System.Collections.Generic.List<string>().Sort(null!); ", " new System.Collections.Generic.List<string>().Sort(string.Compare); ", " _ = string.Compare(\"a\", \"b\", true); ",
    ];

    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_fix_leaves_code_that_compiles(string file)
    {
        var token = TestContext.Current.CancellationToken;
        var source = await File.ReadAllTextAsync(Path.Combine(HuntSources.Root, file), token);
        var options = Options(file, (text, random) => InBlocks(text, random, Fixable), noNewErrors: true);
        await RuleHunt.RunAsync(new SortedTextAnalyzer(), new SortedTextCodeFix(), source, options, token);
        await RuleHunt.RunBrokenAsync(new SortedTextAnalyzer(), new SortedTextCodeFix(), source, options, token);
    }

    protected override string Change(string source, Random random) => InBlocks(source, random, Sorts);
}

public sealed class TextWithoutCultureHunts : RuleHunts<TextWithoutCultureAnalyzer>
{
    private static readonly string[] Texts =
    [
        " _ = $\"{1.5}\"; ", " _ = \"x\" + 1.5; ", " _ = 1.5.ToString(); ", " _ = string.Join(\",\", new object[] { 1.5 }); ", " new System.Text.StringBuilder().Append(1.5); ",
        " _ = $\"{Missing:}\"; ", " _ = \"x\" + Missing(1.5) + ; ", " _ = $\"{1.5:F2\"; ", " _ = new object().ToString(); ",
        " _ = $\"{System.DateTime.Now:HH'}\"; ", " _ = 1.5.ToString(\"F2\", null); ", " new System.Text.StringBuilder().Append(null, $\"{1.5}\"); ", " _ = string.Join(\",\", new[] { new object().ToString(), \"b\" }); ",
    ];

    protected override string Change(string source, Random random) => InBlocks(source, random, Texts);
}
