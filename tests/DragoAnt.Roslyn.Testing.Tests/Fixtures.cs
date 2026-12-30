using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing.Tests;

/// <summary>A rule in one line: which places of a tree it reports.</summary>
internal sealed class Rule(Func<SemanticModel, IEnumerable<TextSpan>> find, bool enabled = true) : DiagnosticAnalyzer
{
    private readonly DiagnosticDescriptor _descriptor = new("T1", "Title", "Message", "Tests", DiagnosticSeverity.Warning, enabled);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [_descriptor];

    /// <summary>Reports every place where the text has the word.</summary>
    public static Rule Word(string word, bool enabled = true) => new(model => Places(model.SyntaxTree.ToString(), word), enabled);

    public static IEnumerable<TextSpan> Places(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + word.Length, StringComparison.Ordinal))
        {
            yield return new TextSpan(at, word.Length);
        }
    }

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSemanticModelAction(model =>
        {
            foreach (var span in find(model.SemanticModel))
            {
                model.ReportDiagnostic(Diagnostic.Create(_descriptor, Location.Create(model.SemanticModel.SyntaxTree, span)));
            }
        });
    }
}

/// <summary>Fixes that replace the reported text, one per replacement.</summary>
internal sealed class Fix(params Func<string, string>[] replace) : CodeFixProvider
{
    public bool WithFixAll { get; init; } = true;

    public string Id { get; init; } = "T1";

    /// <summary>What the fix does outside the text of the file.</summary>
    public Func<Document, Document> Elsewhere { get; init; } = document => document;

    /// <summary>The start of the equivalence key, from the text that begins at the finding. Null: no fix is offered.</summary>
    public Func<string, string?> Key { get; init; } = _ => string.Empty;

    public override ImmutableArray<string> FixableDiagnosticIds => [Id];

    public override FixAllProvider? GetFixAllProvider() => WithFixAll ? WellKnownFixAllProviders.BatchFixer : null;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        if (Key((await context.Document.GetTextAsync(context.CancellationToken)).ToString()[context.Span.Start..]) is not { } key)
        {
            return;
        }

        for (var i = 0; i < replace.Length; i++)
        {
            var to = replace[i];
            context.RegisterCodeFix(CodeAction.Create($"Fix {i}", async token =>
            {
                var text = await context.Document.GetTextAsync(token);
                return Elsewhere(context.Document.WithText(text.Replace(context.Span, to(text.ToString(context.Span)))));
            }, $"{key}Fix {i}"), context.Diagnostics);
        }
    }
}
