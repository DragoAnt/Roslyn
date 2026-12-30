using System;
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>DA0003: a catch of every error leaves a trace of it.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SwallowedErrorAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0003";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "An error does not disappear",
        messageFormat: "Every error ends here without a trace, a bug as well as the one you expect. Fix: catch only the exception you expect, or log it, or rethrow. If any error may be dropped here, say why in a comment in the block.",
        category: "Errors",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The caller gets null or nothing and goes on, and the real cause shows up later in another place, or never.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0003.md");

    private static readonly ImmutableArray<string> CleanUp = ImmutableArray.Create(
        "Dispose", "DisposeAsync", "Close", "CloseAsync", "Rollback", "RollbackAsync", "Abort", "Kill", "DeleteFile", "DeleteDirectory");

    // WHY: File.Delete cleans up, but Delete and Cancel of the project itself are often what the user asked for.
    private static readonly ImmutableArray<string> CleanUpInSystem = ImmutableArray.Create("Delete", "Cancel", "CancelAsync");

    private static readonly ImmutableArray<string> Waits = ImmutableArray.Create("ConfigureAwait", "WaitAsync", "AsTask", "Wait", "GetAwaiter", "GetResult");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var exception = start.Compilation.GetTypeByMetadataName("System.Exception");
            start.RegisterSyntaxNodeAction(node => Check(node, exception), SyntaxKind.CatchClause);
        });
    }

    private static void Check(SyntaxNodeAnalysisContext context, INamedTypeSymbol? exception)
    {
        var caught = (CatchClauseSyntax)context.Node;
        if (caught.Filter is null
            && caught.Block.Statements.All(statement => IsSilent(statement, context.SemanticModel))
            && !caught.DescendantTrivia().Any(trivia => Reasons.IsComment(trivia) && Reasons.IsReason(trivia.ToString()))
            && !IsCleanUp((TryStatementSyntax)caught.Parent!, context.SemanticModel)
            && !IsInTryMethod(caught)
            && (caught.Declaration is null
                || SymbolEqualityComparer.Default.Equals(context.SemanticModel.GetTypeInfo(caught.Declaration.Type, context.CancellationToken).Type, exception)))
        {
            var end = caught.Declaration?.Span.End ?? caught.CatchKeyword.Span.End;
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, Location.Create(caught.SyntaxTree, TextSpan.FromBounds(caught.SpanStart, end))));
        }
    }

    // WHY: any other statement may log the error, count it or put something back, and nobody but the author knows which.
    private static bool IsSilent(StatementSyntax statement, SemanticModel model) => statement switch
    {
        ReturnStatementSyntax { Expression: var value } => value is null || IsNothing(value, model),
        ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Right: var value } } => IsNothing(value, model),
        _ => statement.IsKind(SyntaxKind.ContinueStatement) || statement.IsKind(SyntaxKind.BreakStatement) || statement.IsKind(SyntaxKind.EmptyStatement),
    };

    private static bool IsNothing(ExpressionSyntax value, SemanticModel model) => value switch
    {
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.DefaultLiteralExpression) || literal.Token.Value is null or false or "" or 0 or 0u or 0L or 0ul or 0f or 0d or 0m,
        ParenthesizedExpressionSyntax inner => IsNothing(inner.Expression, model),
        PostfixUnaryExpressionSyntax { Operand: var operand } => IsNothing(operand, model),
        DefaultExpressionSyntax => true,
        CollectionExpressionSyntax { Elements.Count: 0 } => true,
        BaseObjectCreationExpressionSyntax { ArgumentList: null or { Arguments.Count: 0 }, Initializer: null or { Expressions.Count: 0 } } =>
            value is ImplicitObjectCreationExpressionSyntax || IsObjectOrCollection(model.GetTypeInfo(value).Type),
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty" } => true,
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty" }, ArgumentList.Arguments.Count: 0 } => true,
        _ => false,
    };

    // WHY: new NotFoundResult() tells the caller what went wrong.
    private static bool IsObjectOrCollection(ITypeSymbol? type) =>
        type is not null
        && (type.SpecialType == SpecialType.System_Object || type.AllInterfaces.Any(parent => parent.SpecialType == SpecialType.System_Collections_IEnumerable));

    // WHY: a clean-up must not hide the error that made it necessary, so what it throws itself is dropped on purpose.
    private static bool IsCleanUp(TryStatementSyntax tried, SemanticModel model) =>
        tried.Ancestors().TakeWhile(IsInsideMember).Any(node => node.IsKind(SyntaxKind.CatchClause) || node.IsKind(SyntaxKind.FinallyClause))
        || CleanUp.Contains(MemberName(tried))
        || (tried.Block.DescendantNodes().OfType<ExpressionStatementSyntax>().Where(call => !IsForgotten(call)).ToList() is { Count: > 0 } calls
            && calls.All(call => IsCleanUpCall(call.Expression, model))
            && !tried.Block.DescendantNodes().Any(node => node is ReturnStatementSyntax { Expression: not null } or LocalDeclarationStatementSyntax));

    // WHY: connection = null after connection.Dispose() is a part of the clean-up.
    private static bool IsForgotten(ExpressionStatementSyntax statement) =>
        statement.Expression is AssignmentExpressionSyntax { Right: var value } assigned && assigned.IsKind(SyntaxKind.SimpleAssignmentExpression) && value.IsKind(SyntaxKind.NullLiteralExpression);

    private static bool IsCleanUpCall(ExpressionSyntax expression, SemanticModel model) => expression switch
    {
        AwaitExpressionSyntax awaited => IsCleanUpCall(awaited.Expression, model),
        AssignmentExpressionSyntax assignment => IsCleanUpCall(assignment.Right, model),
        ParenthesizedExpressionSyntax inner => IsCleanUpCall(inner.Expression, model),
        ConditionalAccessExpressionSyntax conditional => IsCleanUpCall(conditional.WhenNotNull, model),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax waited } } call when Waits.Contains(CalledName(call)) =>
            IsCleanUpCall(waited, model),
        InvocationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } all } call when CalledName(call) == "WhenAll" =>
            all.All(one => IsCleanUpCall(one.Expression, model)),
        InvocationExpressionSyntax call =>
            CleanUp.Contains(CalledName(call))
            || (CleanUpInSystem.Contains(CalledName(call)) && IsInSystem(model.GetSymbolInfo(call).Symbol?.ContainingNamespace)),
        _ => false,
    };

    private static bool IsInSystem(INamespaceSymbol? space) =>
        space is { IsGlobalNamespace: false } && (space.ContainingNamespace.IsGlobalNamespace ? space.Name == "System" : IsInSystem(space.ContainingNamespace));

    private static string CalledName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        IdentifierNameSyntax name => name.Identifier.ValueText,
        _ => string.Empty,
    };

    private static bool IsInTryMethod(SyntaxNode node) => MemberName(node).StartsWith("Try", StringComparison.Ordinal);

    private static string MemberName(SyntaxNode node) => node.Ancestors().FirstOrDefault(ancestor => !IsInsideMember(ancestor)) switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        LocalFunctionStatementSyntax function => function.Identifier.ValueText,
        DestructorDeclarationSyntax => "Dispose",
        _ => string.Empty,
    };

    private static bool IsInsideMember(SyntaxNode node) => node is not (MemberDeclarationSyntax or LocalFunctionStatementSyntax);
}
