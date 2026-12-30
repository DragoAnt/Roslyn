using DragoAnt.Roslyn.Testing;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Puts comments between all tokens of real code, runs the rule and its fix, and compares the code without comments.</summary>
public sealed class CommentHuntTests
{
    private static readonly string[] Comments =
    [
        "/* x */", "/*x*/", " /* x */ ", "/* a\n   b */", " // x\n", "//x\n", "\n// x\n// y\n", "\n    // x\n", "\n/* x */\n", "\t// x\n", "\n// x\n\n// y\n", "/* x */ // y\n", "/*\n * x\n */", "////x\n",
    ];

    private static readonly string[] AlsoKept =
        [.. Comments, "/* WHY: x */", "/*\n * WHY: x\n */", " // WHY: x\n", "\n// WHY: x\n// y\n", "\n// x\n// WHY: x\n", "\n// TODO x\n", "\n/// x\n"];

    /// <summary>The folder to hunt in: this repository, or the one HUNT_SOURCES names.</summary>
    private static string Root => Environment.GetEnvironmentVariable("HUNT_SOURCES") is { Length: > 0 } named ? named : Repository.Root;

    public static TheoryData<string> Files() => new(RuleHunt.Files(Root));

    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_fix_changes_comments_only(string file)
    {
        var source = await File.ReadAllTextAsync(Path.Combine(Root, file), TestContext.Current.CancellationToken);
        await Task.WhenAll(
            Task.Run(() => Hunt(source, file, Comments)),
            Task.Run(() => Hunt(source, file, AlsoKept, seed: 1)),
            Task.Run(() => Hunt(source, file, Comments, seed: 2)),
            Task.Run(() => Hunt(source, file, AlsoKept, seed: 3)));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Broken_code_breaks_neither_the_rule_nor_the_fix(string file)
    {
        var source = await File.ReadAllTextAsync(Path.Combine(Root, file), TestContext.Current.CancellationToken);
        await RuleHunt.RunBrokenAsync(new CommentSaysWhyAnalyzer(), new CommentSaysWhyCodeFix(), source, Options(file, AlsoKept), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_hunt_has_comments_to_find() =>
        Assert.InRange(await Hunt("class Cart { int Count; void Add() { Count++; } }", "Cart.cs", Comments), 5, 40);

    private static Task<int> Hunt(string source, string file, string[] comments, int seed = 0) =>
        RuleHunt.RunAsync(new CommentSaysWhyAnalyzer(), new CommentSaysWhyCodeFix(), source, Options(file, comments, seed), TestContext.Current.CancellationToken);

    private static RuleHuntOptions Options(string file, string[] comments, int seed = 0) => new()
    {
        File = file,
        Seed = seed,
        Change = (source, random) => RuleHunt.Salt(source, random, comments),
        References = [],
        SameTokens = true,
        NothingLeft = true,
        Check = (before, after) => Assert.Equal(WithReason(before), WithReason(after)),
    };

    private static int WithReason(string text) => text.Split("WHY: x").Length + text.Split("TODO x").Length + text.Split("/// x").Length;
}
