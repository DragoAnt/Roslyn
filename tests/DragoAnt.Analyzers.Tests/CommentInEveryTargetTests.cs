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
    public async Task Fix_all_is_quick_with_thousands_of_comments()
    {
        using var workspace = new AdhocWorkspace();
        var source = $"class Cart\n{{\n{string.Concat(Enumerable.Repeat("    // one\n    int A() => /* two */ 1;\n", 10_000))}}}\n";
        var document = Add(workspace, "NET10_0", source);
        var watch = Stopwatch.StartNew();

        var solution = await FixAll(workspace.CurrentSolution, document);

        Assert.DoesNotContain("/", (await solution.GetDocument(document)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString(), StringComparison.Ordinal);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"It took {watch.Elapsed}.");
    }

    private static DocumentId Add(AdhocWorkspace workspace, string symbol, string source)
    {
        var project = workspace.AddProject(ProjectInfo.Create(
            ProjectId.CreateNewId(), VersionStamp.Default, symbol, symbol, LanguageNames.CSharp, parseOptions: new CSharpParseOptions(preprocessorSymbols: [symbol])));
        return workspace.AddDocument(DocumentInfo.Create(
            DocumentId.CreateNewId(project.Id), "Cart.cs", loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Default)), filePath: "/Cart.cs")).Id;
    }

    private static async Task<Solution> FixAll(Solution solution, DocumentId document)
    {
        var fix = new CommentSaysWhyCodeFix();
        var context = new FixAllContext(solution.GetDocument(document)!, fix, FixAllScope.Solution, "Delete the comment", fix.FixableDiagnosticIds, new Found(), TestContext.Current.CancellationToken);
        var action = await fix.GetFixAllProvider().GetFixAsync(context);
        return Assert.IsType<ApplyChangesOperation>(Assert.Single(await action!.GetOperationsAsync(TestContext.Current.CancellationToken))).ChangedSolution;
    }

    private sealed class Found : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            await (await project.GetCompilationAsync(cancellationToken))!.WithAnalyzers([new CommentSaysWhyAnalyzer()]).GetAnalyzerDiagnosticsAsync(cancellationToken);

        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken) => GetAllDiagnosticsAsync(document.Project, cancellationToken);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());
    }
}
