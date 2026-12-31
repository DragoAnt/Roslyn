using System;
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
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>Passes <c>StringComparer.Ordinal</c> to what DA0006 reports. It only adds and replaces single words, so comments and nested findings stay as they are.</summary>
// WHY: every change is compiled before it is offered. A finding without a fix is better than code that does not build.
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class SortedTextCodeFix : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(SortedTextAnalyzer.Id);

    /// <inheritdoc />
    // WHY: the batch fixer drops one of two findings that are inside each other, and fixes nothing at all when the first finding of a solution has no fix.
    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(async (context, document, diagnostics) =>
        await FixAsync(document, await InEveryTargetAsync(context, document, diagnostics).ConfigureAwait(false), context.CancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            var edits = await EditsAsync(context.Document, [diagnostic], context.CancellationToken).ConfigureAwait(false);
            if (await FixAsync(context.Document, edits, context.CancellationToken).ConfigureAwait(false) is { } repaired)
            {
                context.RegisterCodeFix(CodeAction.Create($"Pass {diagnostic.Properties[SortedTextAnalyzer.Fix]}", _ => Task.FromResult(repaired), nameof(SortedTextCodeFix)), diagnostic);
            }
        }
    }

    // WHY: with several target frameworks a file is one document for each, and #if can hide a finding in one of them.
    // Different results for the same file don't merge, and dotnet format writes merge markers into it.
    private static async Task<List<Edit>> InEveryTargetAsync(FixAllContext context, Document document, ImmutableArray<Diagnostic> diagnostics)
    {
        var edits = await EditsAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false);
        foreach (var linked in document.GetLinkedDocumentIds())
        {
            var other = context.Solution.GetDocument(linked)!;
            edits.AddRange(await EditsAsync(other, await context.GetDocumentDiagnosticsAsync(other).ConfigureAwait(false), context.CancellationToken).ConfigureAwait(false));
        }

        // WHY: every target has to come to the same text, whichever of them starts.
        return [.. edits.OrderBy(edit => edit.Finding).ThenBy(edit => edit.Changes[0].NewText, StringComparer.Ordinal).GroupBy(edit => edit.Finding).Select(same => same.First())];
    }

    /// <summary>The document with all changes that compile together, in every target; <see langword="null"/> without one.</summary>
    private static async Task<Document?> FixAsync(Document document, List<Edit> edits, CancellationToken cancellationToken)
    {
        if (edits.Count == 0)
        {
            return null;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        List<Document> targets = [document, .. document.GetLinkedDocumentIds().Select(id => document.Project.Solution.GetDocument(id)!)];
        var before = new List<ILookup<string, Diagnostic>>();
        foreach (var target in targets)
        {
            before.Add(await ErrorsAsync(target).ConfigureAwait(false));
        }

        var all = With(edits);
        if (all is not null && await CompilesAsync(all).ConfigureAwait(false))
        {
            return document.WithText(all);
        }

        var kept = new List<Edit>();
        SourceText? repaired = null;
        foreach (var edit in edits.Count > 1 ? edits : [])
        {
            if (With([.. kept, edit]) is { } more && await CompilesAsync(more).ConfigureAwait(false))
            {
                kept.Add(edit);
                repaired = more;
            }
        }

        return repaired is null ? null : document.WithText(repaired);

        SourceText? With(List<Edit> some)
        {
            var changes = some.SelectMany(edit => edit.Changes).GroupBy(change => change.Span)
                .Select(same => new TextChange(same.Key, string.Concat(same.Select(change => change.NewText)))).OrderBy(change => change.Span).ToList();
            return changes.Zip(changes.Skip(1), (one, next) => one.Span.End <= next.Span.Start).All(isApart => isApart) ? text.WithChanges(changes) : null;
        }

        async Task<bool> CompilesAsync(SourceText changed)
        {
            for (var index = 0; index < targets.Count; index++)
            {
                var after = await ErrorsAsync(targets[index].WithText(changed)).ConfigureAwait(false);
                if (after.Any(errors => errors.Count() > before[index][errors.Key].Count()))
                {
                    return false;
                }
            }

            return true;
        }

        async Task<ILookup<string, Diagnostic>> ErrorsAsync(Document target) =>
            (await target.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!
                .GetDiagnostics(cancellationToken: cancellationToken).Where(found => found.Severity == DiagnosticSeverity.Error).ToLookup(found => found.Id, StringComparer.Ordinal);
    }

    private static async Task<List<Edit>> EditsAsync(Document document, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var edits = new List<Edit>();
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Id == SortedTextAnalyzer.Id
                && diagnostic.Properties.TryGetValue(SortedTextAnalyzer.Fix, out var written) && written is not null
                && root!.FullSpan.Contains(diagnostic.Location.SourceSpan)
                && Changes(root.FindToken(diagnostic.Location.SourceSpan.Start), written, model!, cancellationToken) is { Length: > 0 } changes)
            {
                edits.Add(new Edit(diagnostic.Location.SourceSpan, changes));
            }
        }

        return edits;
    }

    private static TextChange[]? Changes(SyntaxToken name, string written, SemanticModel model, CancellationToken cancellationToken)
    {
        if (written == "string.CompareOrdinal")
        {
            return name.ValueText == "Compare" ? [new TextChange(name.Span, "CompareOrdinal")] : null;
        }

        // WHY: #if can hide another half of the call, and nobody compiles that one here.
        var sort = name.Parent?.AncestorsAndSelf().FirstOrDefault(node => node is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax);
        if (sort is null || sort.ContainsDirectives)
        {
            return null;
        }

        var value = Named(written, model, sort.SpanStart);
        return (sort, model.GetOperation(sort, cancellationToken)) switch
        {
            (InvocationExpressionSyntax call, IInvocationOperation { TargetMethod: { Name: "CompareTo" } }) => Turned(call, value),
            (InvocationExpressionSyntax call, IInvocationOperation { TargetMethod: { } method } operation) =>
                Passed(call.ArgumentList, operation.Arguments, value, NameOf(method), isFirst: method.Name.StartsWith("Create", StringComparison.Ordinal)),
            (BaseObjectCreationExpressionSyntax { ArgumentList: { } list }, IObjectCreationOperation operation) => Passed(list, operation.Arguments, value, "comparer", isFirst: false),
            (ObjectCreationExpressionSyntax creation, _) => [new TextChange(new TextSpan(creation.Type.Span.End, 0), $"({value})")],
            _ => null,
        };
    }

    private static string NameOf(IMethodSymbol method) => method switch
    {
        { ContainingType.SpecialType: SpecialType.System_String } => "comparisonType",
        { Name: "ToImmutableSortedDictionary" } => "keyComparer",
        _ => "comparer",
    };

    /// <summary>a.CompareTo(b) as string.Compare(a, b, StringComparison.Ordinal).</summary>
    private static TextChange[]? Turned(InvocationExpressionSyntax call, string value)
    {
        // WHY: a?.Name.CompareTo(b) is null when a is, and string.Compare is not.
        if (call is not { Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access, ArgumentList: { Arguments: { Count: 1 } arguments } list }
            || StartsInConditionalAccess(access.Expression)
            || list.OpenParenToken.IsMissing || list.CloseParenToken.IsMissing
            || HasComment(access.OperatorToken.TrailingTrivia) || HasComment(access.Name.GetLeadingTrivia()) || HasComment(access.Name.GetTrailingTrivia()) || HasComment(list.OpenParenToken.LeadingTrivia))
        {
            return null;
        }

        var receiver = access.Expression;
        var hasComment = HasComment(receiver.GetTrailingTrivia()) || HasComment(access.OperatorToken.LeadingTrivia);
        return
        [
            new TextChange(new TextSpan(receiver.SpanStart, 0), "string.Compare("),
            new TextChange(
                TextSpan.FromBounds(hasComment ? access.OperatorToken.SpanStart : receiver.Span.End, list.OpenParenToken.Span.End),
                list.OpenParenToken.HasTrailingTrivia || arguments[0].HasLeadingTrivia ? "," : ", "),
            new TextChange(new TextSpan(arguments[0].Span.End, 0), arguments[0].NameColon is null ? $", {value}" : $", comparisonType: {value}"),
        ];
    }

    private static bool StartsInConditionalAccess(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case MemberBindingExpressionSyntax or ElementBindingExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case InvocationExpressionSyntax call:
                    expression = call.Expression;
                    break;
                case ElementAccessExpressionSyntax element:
                    expression = element.Expression;
                    break;
                case PostfixUnaryExpressionSyntax postfix:
                    expression = postfix.Operand;
                    break;
                default:
                    return false;
            }
        }
    }

    private static bool HasComment(SyntaxTriviaList trivia) =>
        trivia.Any(one => !one.IsKind(SyntaxKind.WhitespaceTrivia) && !one.IsKind(SyntaxKind.EndOfLineTrivia));

    private static TextChange[]? Passed(ArgumentListSyntax list, ImmutableArray<IArgumentOperation> arguments, string value, string name, bool isFirst)
    {
        if (list.OpenParenToken.IsMissing || list.CloseParenToken.IsMissing)
        {
            return null;
        }

        // WHY: what stands in the place already says nothing, and a second comparer does not compile.
        var isNamed = list.Arguments.Any(argument => argument.NameColon is not null);
        foreach (var argument in arguments)
        {
            // WHY: the operation of null! or (null) is the null inside.
            if (argument is { ArgumentKind: ArgumentKind.Explicit, Parameter: { } parameter }
                && argument.Syntax.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault(one => one.Parent == list) is { } given)
            {
                if (parameter.OriginalDefinition.Type.Name is "IComparer" or "Comparison" or "TComparer")
                {
                    return [new TextChange(given.Expression.Span, value)];
                }

                // WHY: string.Compare(a, b, ignoreCase) has a StringComparison in the same place, under another name.
                if (name == "comparisonType" && parameter.Type.SpecialType == SpecialType.System_Boolean)
                {
                    return [new TextChange(given.Span, isNamed ? $"{name}: {value}" : value)];
                }
            }
        }

        if (list.Arguments.Count == 0)
        {
            return [new TextChange(new TextSpan(list.OpenParenToken.Span.End, 0), value)];
        }

        // WHY: ImmutableSortedSet.Create takes the comparer in front of the items, and every other method behind them.
        return isFirst
            ? [new TextChange(new TextSpan(list.OpenParenToken.Span.End, 0), value + (list.OpenParenToken.HasTrailingTrivia || list.Arguments[0].HasLeadingTrivia ? "," : ", "))]
            : [new TextChange(new TextSpan(list.Arguments.Last().Span.End, 0), isNamed ? $", {name}: {value}" : $", {value}")];
    }

    /// <summary>The shortest name that means the type of .NET at this place.</summary>
    private static string Named(string written, SemanticModel model, int position)
    {
        foreach (var start in new[] { string.Empty, "System." })
        {
            if (model.GetSpeculativeSymbolInfo(position, SyntaxFactory.ParseExpression(start + written), SpeculativeBindingOption.BindAsExpression).Symbol
                is { ContainingType: { Name: "StringComparer" or "StringComparison", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } })
            {
                return start + written;
            }
        }

        return "global::System." + written;
    }

    private sealed class Edit(TextSpan finding, TextChange[] changes)
    {
        public TextSpan Finding { get; } = finding;

        public TextChange[] Changes { get; } = changes;
    }
}
