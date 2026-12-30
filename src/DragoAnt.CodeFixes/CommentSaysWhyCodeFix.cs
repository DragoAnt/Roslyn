using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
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
    // WHY: the batch fixer deletes each comment on its own, and two comments alone on a line would leave it empty.
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
        await DeleteAsync(document, diagnostics.Select(diagnostic => diagnostic.Location.SourceSpan), context.CancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            var comment = diagnostic.Location.SourceSpan;
            context.RegisterCodeFix(CodeAction.Create(Title, token => DeleteAsync(context.Document, [comment], token), Title), diagnostic);
        }

        return Task.CompletedTask;
    }

    private static async Task<Document> DeleteAsync(Document document, IEnumerable<TextSpan> comments, CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);

        // WHY: from the last to the first, so the places of the others stay right.
        return document.WithText(comments.Distinct().OrderByDescending(comment => comment.Start).Aggregate(text, Delete));
    }

    private static SourceText Delete(SourceText text, TextSpan comment)
    {
        var first = text.Lines.GetLineFromPosition(comment.Start);
        var last = text.Lines.GetLineFromPosition(comment.End);
        var before = text.ToString(TextSpan.FromBounds(first.Start, comment.Start));
        var after = text.ToString(TextSpan.FromBounds(comment.End, last.End));

        // WHY: the indentation belongs to what follows, code or another comment.
        if (string.IsNullOrWhiteSpace(before) && !string.IsNullOrWhiteSpace(after))
        {
            return text.Replace(TextSpan.FromBounds(comment.Start, last.End - after.TrimStart().Length), string.Empty);
        }

        // WHY: alone on its lines, the comment would leave an empty line; behind code, the spaces before it.
        var delete = string.IsNullOrWhiteSpace(before)
            ? TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak)
            : TextSpan.FromBounds(first.Start + before.TrimEnd().Length, comment.End);

        // WHY: "return /* one */1" without its comment would be "return1".
        var joins = delete.Start > first.Start && comment.End < last.End
            && !" \t)],;".Contains(text[comment.End]) && !"([".Contains(text[delete.Start - 1]);
        return text.Replace(delete, joins ? " " : string.Empty);
    }
}
