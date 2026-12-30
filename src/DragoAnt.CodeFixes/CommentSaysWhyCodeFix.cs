using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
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
        await DeleteAsync(document, await InEveryTargetAsync(context, document, diagnostics).ConfigureAwait(false), context.CancellationToken).ConfigureAwait(false));

    // WHY: with several target frameworks, or in several projects, a file is one document for each. #if hides other comments in each,
    // and each can keep other prefixes. Different results for the same file don't merge, and dotnet format writes merge markers into it.
    private static async Task<IEnumerable<TextSpan>> InEveryTargetAsync(FixAllContext context, Document document, ImmutableArray<Diagnostic> diagnostics)
    {
        var deleted = new HashSet<TextSpan>();
        var kept = new HashSet<TextSpan>();
        await SortAsync(document, diagnostics).ConfigureAwait(false);
        foreach (var linked in document.GetLinkedDocumentIds())
        {
            var other = context.Solution.GetDocument(linked)!;
            var found = await context.GetDocumentDiagnosticsAsync(other).ConfigureAwait(false);

            // WHY: nothing found also means that nobody looked, as with a fix for one project only.
            if (!found.IsEmpty)
            {
                await SortAsync(other, found).ConfigureAwait(false);
            }
        }

        return deleted.Except(kept);

        async Task SortAsync(Document target, ImmutableArray<Diagnostic> found)
        {
            var root = await target.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            var reported = new Queue<TextSpan>(found.Select(diagnostic => diagnostic.Location.SourceSpan).OrderBy(span => span.Start));
            foreach (var comment in root!.DescendantTrivia().Where(IsComment).Select(trivia => trivia.Span))
            {
                while (reported.Count > 0 && reported.Peek().End < comment.End)
                {
                    reported.Dequeue();
                }

                (reported.Count > 0 && reported.Peek().Contains(comment) ? deleted : kept).Add(comment);
            }
        }
    }

    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia);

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
        return document.WithText(text.WithChanges(Runs(comments, text).Select(run => Delete(run, text))));
    }

    /// <summary>Comments on one line with nothing between them count as one.</summary>
    private static List<TextSpan> Runs(IEnumerable<TextSpan> comments, SourceText text)
    {
        var runs = new List<TextSpan>();
        foreach (var comment in comments.Distinct().OrderBy(comment => comment.Start))
        {
            if (runs.Count > 0 && Spaces(runs[runs.Count - 1].End, text) >= comment.Start)
            {
                runs[runs.Count - 1] = TextSpan.FromBounds(runs[runs.Count - 1].Start, System.Math.Max(runs[runs.Count - 1].End, comment.End));
            }
            else
            {
                runs.Add(comment);
            }
        }

        return runs;
    }

    /// <summary>Where the white space from <paramref name="start"/> on ends, on the same line.</summary>
    private static int Spaces(int start, SourceText text)
    {
        while (start < text.Length && char.IsWhiteSpace(text[start]) && !SyntaxFacts.IsNewLine(text[start]))
        {
            start++;
        }

        return start;
    }

    private static TextChange Delete(TextSpan comment, SourceText text)
    {
        var first = text.Lines.GetLineFromPosition(comment.Start);
        var last = text.Lines.GetLineFromPosition(comment.End);
        var before = text.ToString(TextSpan.FromBounds(first.Start, comment.Start));
        var after = text.ToString(TextSpan.FromBounds(comment.End, last.End));

        if (string.IsNullOrWhiteSpace(before))
        {
            // WHY: alone on its lines, the comment would leave an empty line; in front of code, the indentation belongs to the code.
            return new TextChange(
                string.IsNullOrWhiteSpace(after)
                    ? TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak)
                    : TextSpan.FromBounds(comment.Start, last.End - after.TrimStart().Length),
                string.Empty);
        }

        var start = first.Start + before.TrimEnd().Length;
        if ("([".Contains(text[start - 1]))
        {
            return new TextChange(TextSpan.FromBounds(start, last.End - after.TrimStart().Length), string.Empty);
        }

        // WHY: "return /* one */1" without its comment would be "return1".
        var joins = comment.End < last.End && !" \t)],;".Contains(text[comment.End]);
        return new TextChange(TextSpan.FromBounds(start, comment.End), joins ? " " : string.Empty);
    }
}
