using System;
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
using Microsoft.CodeAnalysis.Simplification;

namespace DragoAnt.Analyzers;

/// <summary>Passes <c>StringComparer.Ordinal</c> to what DA0006 reports.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp), Shared]
public sealed class SortedTextCodeFix : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(SortedTextAnalyzer.Id);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Properties.TryGetValue(SortedTextAnalyzer.Fix, out var passed)
                && passed is not null
                && root!.FindToken(diagnostic.Location.SourceSpan.Start).Parent?.AncestorsAndSelf().FirstOrDefault(node => node is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax) is ExpressionSyntax sort
                && Fixed(sort, passed) is { } fixedSort)
            {
                context.RegisterCodeFix(
                    CodeAction.Create($"Pass {passed}", token => ReplaceAsync(context.Document, sort, fixedSort, token), nameof(SortedTextCodeFix)), diagnostic);
            }
        }
    }

    private static async Task<Document> ReplaceAsync(Document document, ExpressionSyntax sort, ExpressionSyntax fixedSort, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        return document.WithSyntaxRoot(root!.ReplaceNode(sort, fixedSort));
    }

    private static ExpressionSyntax? Fixed(ExpressionSyntax sort, string passed)
    {
        var argument = SyntaxFactory.Argument(SyntaxFactory.ParseExpression("global::System." + passed).WithAdditionalAnnotations(Simplifier.Annotation));
        switch (sort)
        {
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CompareTo" } access, ArgumentList.Arguments: { Count: 1 } other }:
                return SyntaxFactory.InvocationExpression(
                        SyntaxFactory.ParseExpression("string.Compare"),
                        SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList<ArgumentSyntax>(
                            new SyntaxNodeOrTokenList(SyntaxFactory.Argument(access.Expression.WithoutTrivia()), Comma(), other[0].WithNameColon(null), Comma(), argument))))
                    .WithTriviaFrom(sort);

            // WHY: a?.CompareTo(b) is null when a is, and string.Compare is not.
            case InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "CompareTo" } }:
                return null;

            case InvocationExpressionSyntax call:
                return call.WithArgumentList(With(call.ArgumentList, argument, IsCreate(call), passed));

            case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } creation:
                return creation.WithArgumentList(With(arguments, argument, isFirst: false, passed));

            case ObjectCreationExpressionSyntax creation:
                return creation
                    .WithType(creation.Type.WithoutTrailingTrivia())
                    .WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SingletonSeparatedList(argument)).WithTrailingTrivia(creation.Type.GetTrailingTrivia()));

            default:
                return null;
        }
    }

    // WHY: ImmutableSortedSet.Create takes the comparer in front of the items, and every other method behind them.
    private static bool IsCreate(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access && access.Name.Identifier.ValueText.StartsWith("Create", StringComparison.Ordinal);

    private static ArgumentListSyntax With(ArgumentListSyntax list, ArgumentSyntax argument, bool isFirst, string passed)
    {
        // WHY: a null in the place of the comparer says nothing, and a second comparer does not compile.
        var places = isFirst ? list.Arguments.Take(1) : passed.StartsWith("StringComparer", StringComparison.Ordinal) ? list.Arguments : [];
        if (places.FirstOrDefault(given => IsNull(given.Expression)) is { } empty)
        {
            return list.ReplaceNode(empty.Expression, argument.Expression.WithTriviaFrom(empty.Expression));
        }

        if (list.Arguments.Count == 0)
        {
            return list.WithArguments(SyntaxFactory.SingletonSeparatedList(argument));
        }

        if (isFirst)
        {
            return list.WithArguments(SyntaxFactory.SeparatedList<ArgumentSyntax>(new SyntaxNodeOrTokenList(argument, Comma()).AddRange(list.Arguments.GetWithSeparators())));
        }

        var last = list.Arguments.Last();
        var before = list.Arguments.Replace(last, last.WithoutTrailingTrivia()).GetWithSeparators();
        return list.WithArguments(SyntaxFactory.SeparatedList<ArgumentSyntax>(before.Add(Comma()).Add(argument.WithTrailingTrivia(last.GetTrailingTrivia()))));
    }

    private static bool IsNull(ExpressionSyntax value) =>
        value.IsKind(SyntaxKind.NullLiteralExpression) || value.IsKind(SyntaxKind.DefaultLiteralExpression) || value.IsKind(SyntaxKind.DefaultExpression);

    private static SyntaxToken Comma() => SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space);
}
