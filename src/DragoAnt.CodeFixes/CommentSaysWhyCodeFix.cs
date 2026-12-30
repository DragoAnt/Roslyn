using System.Collections.Immutable;
using System.Composition;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>Deletes the comment DA0001 reports.</summary>
// WHY: it never writes the prefix. A WHY: nobody thought about is the comment the rule is against.
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class CommentSaysWhyCodeFix : CodeFixProvider
{
    private const string Title = "Delete the comment";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(CommentSaysWhyAnalyzer.Id);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            var comment = diagnostic.Location.SourceSpan;
            context.RegisterCodeFix(CodeAction.Create(Title, token => DeleteAsync(context.Document, comment, token), Title), diagnostic);
        }

        return Task.CompletedTask;
    }

    private static async Task<Document> DeleteAsync(Document document, TextSpan comment, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        var first = text.Lines.GetLineFromPosition(comment.Start);
        var last = text.Lines.GetLineFromPosition(comment.End);
        var before = text.ToString(TextSpan.FromBounds(first.Start, comment.Start));
        var after = text.ToString(TextSpan.FromBounds(comment.End, last.End));

        // WHY: alone on its lines, the comment would leave an empty line; behind code, the spaces before it.
        var delete = string.IsNullOrWhiteSpace(before) && string.IsNullOrWhiteSpace(after)
            ? TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak)
            : TextSpan.FromBounds(first.Start + before.TrimEnd().Length, comment.End);

        // WHY: "return /* one */1" without its comment would be "return1".
        var joins = delete.Start > first.Start && comment.End < last.End
            && !" \t)],;".Contains(text[comment.End]) && !"([".Contains(text[delete.Start - 1]);
        return document.WithText(text.Replace(delete, joins ? " " : string.Empty));
    }
}
