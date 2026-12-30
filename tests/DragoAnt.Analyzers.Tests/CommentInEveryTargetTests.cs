using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers.Tests;

public sealed class CommentInEveryTargetTests
{
    // WHY: two different results for one file become merge markers in it when dotnet format writes them.
    [Fact]
    public async Task Fix_all_gives_a_file_the_same_text_for_every_target_framework()
    {
        const string source = """
            public class Cart
            {
                public void M()
                {
            #if NET8_0
                    // eight
                    M(); // x
            #endif
                    // shared
                    M(); /* y */ // z
            #if NET10_0
                    /* ten */ M();
            #else
                    M(); // not ten
            #endif
                }
            }
            """;
        const string expected = """
            public class Cart
            {
                public void M()
                {
            #if NET8_0
                    M();
            #endif
                    M();
            #if NET10_0
                    M();
            #else
                    M();
            #endif
                }
            }
            """;
        using var workspace = new AdhocWorkspace();
        var documents = new[] { "NET8_0", "NET10_0" }.Select(symbol => Add(workspace, symbol, source)).ToList();

        var solution = await FixAll(workspace.CurrentSolution, documents[0]);

        foreach (var document in documents)
        {
            Assert.Equal(expected, (await solution.GetDocument(document)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString());
        }
    }

    [Fact]
    public async Task A_comment_that_one_project_keeps_stays()
    {
        const string source = "class Cart\n{\n    // plain\n    // SAFETY: pinned\n    int Limit = 5; // the limit\n}\n";
        using var workspace = new AdhocWorkspace();
        var keeps = Add(workspace, "Keeps", source, "is_global = true\nDA0001.kept_prefixes = SAFETY:\n");
        var other = Add(workspace, "Other", source);

        foreach (var start in new[] { keeps, other })
        {
            var solution = await FixAll(workspace.CurrentSolution, start);
            foreach (var document in new[] { keeps, other })
            {
                Assert.Equal(
                    "class Cart\n{\n    // SAFETY: pinned\n    int Limit = 5;\n}\n",
                    (await solution.GetDocument(document)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString());
            }
        }
    }

    [Theory]
    [InlineData("\f")]
    [InlineData("\u00a0")]
    [InlineData("\t ")]
    [InlineData("")]
    public async Task Any_white_space_between_two_comments_goes_with_them(string space)
    {
        using var workspace = new AdhocWorkspace();
        var document = Add(workspace, "NET10_0", $"class Cart {{ int A() => System.Math.Abs(/*a*/{space}/*b*/1); }}");

        var solution = await FixAll(workspace.CurrentSolution, document);

        Assert.Equal("class Cart { int A() => System.Math.Abs(1); }", (await solution.GetDocument(document)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString());
    }

    [Fact]
    public async Task Fix_all_is_quick_with_thousands_of_comments()
    {
        using var workspace = new AdhocWorkspace();
        var methods = Enumerable.Range(0, 10_000).Select(number => $"    // one\n    int A{number}() => /* two */ 1;\n");
        var document = Add(workspace, "NET10_0", $"class Cart\n{{\n{string.Concat(methods)}}}\n");
        var found = new Found();
        await found.GetAllDiagnosticsAsync(workspace.CurrentSolution.GetDocument(document)!.Project, TestContext.Current.CancellationToken);
        var watch = Stopwatch.StartNew();

        var solution = await FixAll(workspace.CurrentSolution, document, found);

        Assert.DoesNotContain("/", (await solution.GetDocument(document)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString(), StringComparison.Ordinal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"It took {watch.Elapsed}, and a second or two is normal.");
    }

    private static DocumentId Add(AdhocWorkspace workspace, string symbol, string source, string? globalConfig = null)
    {
        var project = workspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(), VersionStamp.Default, symbol, symbol, LanguageNames.CSharp, parseOptions: new CSharpParseOptions(preprocessorSymbols: [symbol])));
        if (globalConfig is not null)
        {
            workspace.TryApplyChanges(workspace.CurrentSolution.AddAnalyzerConfigDocument(
                DocumentId.CreateNewId(project.Id), ".globalconfig", SourceText.From(globalConfig), filePath: $"/{symbol}/.globalconfig"));
        }

        return workspace.AddDocument(DocumentInfo.Create(
            DocumentId.CreateNewId(project.Id), "Cart.cs", loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Default)), filePath: "/Cart.cs")).Id;
    }

    private static async Task<Solution> FixAll(Solution solution, DocumentId document, Found? found = null)
    {
        var fix = new CommentSaysWhyCodeFix();
        var context = new FixAllContext(solution.GetDocument(document)!, fix, FixAllScope.Solution, "Delete the comment", fix.FixableDiagnosticIds, found ?? new Found(), TestContext.Current.CancellationToken);
        var action = await fix.GetFixAllProvider().GetFixAsync(context);
        return Assert.IsType<ApplyChangesOperation>(Assert.Single(await action!.GetOperationsAsync(TestContext.Current.CancellationToken))).ChangedSolution;
    }

    private sealed class Found : FixAllContext.DiagnosticProvider
    {
        private readonly ConcurrentDictionary<ProjectId, IEnumerable<Diagnostic>> _known = new();

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            if (!_known.TryGetValue(project.Id, out var found))
            {
                var compilation = (await project.GetCompilationAsync(cancellationToken))!;
                _known[project.Id] = found = await compilation.WithAnalyzers([new CommentSaysWhyAnalyzer()], project.AnalyzerOptions).GetAnalyzerDiagnosticsAsync(cancellationToken);
            }

            return found;
        }

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => GetAllDiagnosticsAsync(document.Project, cancellationToken);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());
    }
}
