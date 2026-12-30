using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers.Tests;

/// <summary>Puts comments between all tokens of real code, runs the rule and its fix, and compares the code without comments.</summary>
public sealed class CommentHuntTests
{
    private static readonly string[] Comments =
    [
        "/* x */", "/*x*/", " /* x */ ", "/* a\n   b */", " // x\n", "//x\n", "\n// x\n// y\n", "\n    // x\n", "\n/* x */\n", "\t// x\n", "\n// x\n\n// y\n", "/* x */ // y\n", "/*\n * x\n */", "////x\n",
    ];

    private static readonly string[] Kept = ["/* WHY: x */", "/*\n * WHY: x\n */", " // WHY: x\n", "\n// WHY: x\n// y\n", "\n// TODO x\n", "\n/// x\n"];

    /// <summary>The C# files of a folder: this repository's, or the ones HUNT_SOURCES names.</summary>
    public static IEnumerable<TheoryDataRow<string>> Files()
    {
        var root = Environment.GetEnvironmentVariable("HUNT_SOURCES") is { Length: > 0 } named ? named : Repository.Root;
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal) && !file.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(root, file).Replace(separator, '/'))
            .Order(StringComparer.Ordinal)
            .Select(file => new TheoryDataRow<string>(file));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_fix_changes_comments_only(string file)
    {
        var root = Environment.GetEnvironmentVariable("HUNT_SOURCES") is { Length: > 0 } named ? named : Repository.Root;
        var source = await File.ReadAllTextAsync(Path.Combine(root, file), TestContext.Current.CancellationToken);

        // WHY: a seed from the name finds the same places again after a failure.
        var random = new Random(file.Aggregate(17, (sum, character) => unchecked((sum * 31) + character)));
        foreach (var lineEnd in new[] { "\n", "\r\n" })
        {
            await Check(Salt(source, random, Comments).ReplaceLineEndings(lineEnd), nothingLeft: true);
            await Check(Salt(source, random, [.. Comments, .. Kept]).ReplaceLineEndings(lineEnd), nothingLeft: false);
        }
    }

    private static string Salt(string source, Random random, string[] comments)
    {
        var salted = source;
        var places = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens()
            .Where(token => token.Span.Length > 0 && token.Parent is not null && !InText(token))
            .Select(token => token.SpanStart).OrderBy(_ => random.Next()).Take(20).OrderDescending().ToList();
        foreach (var place in places)
        {
            var with = salted.Insert(place, comments[random.Next(comments.Length)]);

            // WHY: a place where a comment changes the code itself, inside a directive for example, says nothing about the fix.
            if (Code(with) == Code(source))
            {
                salted = with;
            }
        }

        return salted;
    }

    private static bool InText(SyntaxToken token) =>
        token.Kind() is SyntaxKind.InterpolatedStringTextToken or SyntaxKind.InterpolatedStringEndToken or SyntaxKind.InterpolatedRawStringEndToken;

    private static async Task Check(string source, bool nothingLeft)
    {
        using var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("hunt", LanguageNames.CSharp)
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Preview))
            .AddDocument("Hunt.cs", SourceText.From(source));
        var fixedSource = (await (await FixAll(document)).GetTextAsync()).ToString();

        Assert.Equal(Code(source), Code(fixedSource));
        Assert.Empty(await Find(document.WithText(SourceText.From(fixedSource))));
        if (nothingLeft)
        {
            return;
        }

        static int WithReason(string text) => text.Split("WHY: x").Length + text.Split("TODO x").Length + text.Split("/// x").Length;
        Assert.Equal(WithReason(source), WithReason(fixedSource));
    }

    private static async Task<Document> FixAll(Document document)
    {
        var found = await Find(document);
        if (found.IsEmpty)
        {
            return document;
        }

        var fix = new CommentSaysWhyCodeFix();
        var context = new FixAllContext(document, fix, FixAllScope.Document, "Delete the comment", fix.FixableDiagnosticIds, new Found(found), CancellationToken.None);
        var action = await fix.GetFixAllProvider().GetFixAsync(context);
        var operations = await action!.GetOperationsAsync(CancellationToken.None);
        return operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
    }

    private static async Task<ImmutableArray<Diagnostic>> Find(Document document)
    {
        var tree = (await document.GetSyntaxTreeAsync())!;
        var found = await CSharpCompilation.Create("hunt", [tree]).WithAnalyzers([new CommentSaysWhyAnalyzer()]).GetAnalyzerDiagnosticsAsync();
        Assert.All(found, diagnostic => Assert.Equal(CommentSaysWhyAnalyzer.Id, diagnostic.Id));
        return found;
    }

    /// <summary>The tokens and directives, in order: what the compiler sees of a file.</summary>
    private static string Code(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
        var tokens = root.DescendantTokens().Select(token => token.Text.ReplaceLineEndings("\n"));
        var directives = root.DescendantTrivia().Where(trivia => trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia)).Select(trivia => trivia.ToFullString().ReplaceLineEndings("\n").Trim());
        return string.Join('\u0001', tokens) + "\u0002" + string.Join('\u0001', directives);
    }

    private sealed class Found(ImmutableArray<Diagnostic> found) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(found);

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(found);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());
    }
}
