using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Analyzers;

/// <summary>DA0005: an exception says what went wrong.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExceptionSaysWhatAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0005";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "An exception says what went wrong",
        messageFormat: "This '{0}' has no message, so whoever reads the log has to find out what went wrong. Fix: pass a message that says it, with the values that led here.",
        category: "Errors",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The text .NET puts in is the same for every place, like 'Operation is not valid due to the current state of the object'.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0005.md");

    // WHY: a list, because an analyzer cannot see the text a compiled type gives itself. These say the same in every place.
    private static readonly ImmutableArray<string> SaysNothing = ImmutableArray.Create(
        "System.Exception", "System.SystemException", "System.ApplicationException", "System.InvalidOperationException", "System.FormatException", "System.InvalidCastException",
        "System.ArithmeticException", "System.TimeoutException", "System.UnauthorizedAccessException", "System.Collections.Generic.KeyNotFoundException",
        "System.IO.IOException", "System.IO.InvalidDataException", "System.IO.FileNotFoundException", "System.IO.DirectoryNotFoundException",
        "System.Data.DataException", "System.Net.Http.HttpRequestException", "System.Runtime.Serialization.SerializationException",
        "System.Security.SecurityException", "System.Security.Authentication.AuthenticationException", "System.Security.Cryptography.CryptographicException", "System.Xml.XmlException");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            // WHY: in a test the type is enough, and most of these errors are thrown to be caught by the next line.
            if (TestProjects.Contain(start.Compilation))
            {
                return;
            }

            var saysNothing = SaysNothing.Select(start.Compilation.GetTypeByMetadataName).ToImmutableHashSet<ISymbol?>(SymbolEqualityComparer.Default);
            start.RegisterOperationAction(operation => Check(operation, saysNothing), OperationKind.Throw);
        });
    }

    private static void Check(OperationAnalysisContext context, ImmutableHashSet<ISymbol?> saysNothing)
    {
        var thrown = ((IThrowOperation)context.Operation).Exception;
        if (thrown is IConversionOperation conversion)
        {
            thrown = conversion.Operand;
        }

        if (thrown is IObjectCreationOperation { Initializer: null, Constructor: { } constructor } creation
            && HasNoMessage(creation)
            && !IsWholeBody(context.Operation.Syntax)
            && (saysNothing.Contains(constructor.ContainingType)
                || (constructor.ContainingType.InstanceConstructors.Any(TakesText) && HasNoText(constructor, context.Compilation.Assembly, saysNothing, context.CancellationToken))))
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, creation.Syntax.GetLocation(), constructor.ContainingType.Name));
        }
    }

    // WHY: a member that only throws is one this type does not have, and its name in the stack trace says so.
    private static bool IsWholeBody(SyntaxNode thrown) => thrown.Parent switch
    {
        ArrowExpressionClauseSyntax => true,
        BlockSyntax { Statements.Count: 1, Parent: MemberDeclarationSyntax or AccessorDeclarationSyntax } => true,
        _ => false,
    };

    private static bool HasNoMessage(IObjectCreationOperation creation) =>
        creation.Arguments.All(argument => IsNothing(argument.Value) || (argument.ArgumentKind == ArgumentKind.DefaultValue && argument.Parameter is { } omitted && !IsText(omitted)));

    private static bool IsNothing(IOperation value) => value switch
    {
        IConversionOperation conversion => IsNothing(conversion.Operand),
        IFieldReferenceOperation { Field: { Name: "Empty", ContainingType.SpecialType: SpecialType.System_String } } => true,
        _ => value.ConstantValue is { HasValue: true, Value: var constant } && (constant is null || (constant is string text && string.IsNullOrWhiteSpace(text))),
    };

    // WHY: a type of this project may override Message, or make a text itself, so only a constructor that hands nothing but its empty parameters to base has none.
    private static bool HasNoText(IMethodSymbol constructor, IAssemblySymbol project, ImmutableHashSet<ISymbol?> saysNothing, CancellationToken cancellationToken)
    {
        var type = constructor.ContainingType;
        if (saysNothing.Contains(type))
        {
            return true;
        }

        if (!SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, project)
            || type.GetMembers("Message").Any(member => member.IsOverride)
            || ToBase(constructor, cancellationToken) is not { } handed
            || !handed.All(value => IsNothing(value, constructor))
            || (handed.Count == 0 && !constructor.Parameters.IsEmpty))
        {
            return false;
        }

        // WHY: which constructor of the parent runs is not known here, so none of those that fit may make a text.
        var parents = type.BaseType!.InstanceConstructors.Where(parent => parent.Parameters.Length >= handed.Count && parent.Parameters.Skip(handed.Count).All(more => more.IsOptional)).ToList();
        return parents.Count > 0
            && parents.All(parent => !parent.Parameters.Skip(handed.Count).Any(HasDefaultText) && HasNoText(parent, project, saysNothing, cancellationToken));
    }

    private static bool HasDefaultText(IParameterSymbol parameter) => parameter is { HasExplicitDefaultValue: true, ExplicitDefaultValue: string text } && !string.IsNullOrWhiteSpace(text);

    private static bool IsText(IParameterSymbol parameter) => parameter.Type.SpecialType == SpecialType.System_String;

    /// <summary>What a constructor hands to the one of its parent; <see langword="null"/> when it calls another one of its own type.</summary>
    private static IReadOnlyList<ExpressionSyntax>? ToBase(IMethodSymbol constructor, CancellationToken cancellationToken) =>
        constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) switch
        {
            ConstructorDeclarationSyntax { Initializer: { } initializer } => initializer.IsKind(SyntaxKind.BaseConstructorInitializer) ? Values(initializer.ArgumentList) : null,
            TypeDeclarationSyntax { BaseList.Types: var types } => Values(types.OfType<PrimaryConstructorBaseTypeSyntax>().FirstOrDefault()?.ArgumentList),
            _ => [],
        };

    private static IReadOnlyList<ExpressionSyntax> Values(ArgumentListSyntax? arguments) => arguments is null ? [] : arguments.Arguments.Select(argument => argument.Expression).ToList();

    private static bool IsNothing(ExpressionSyntax value, IMethodSymbol constructor) => value switch
    {
        IdentifierNameSyntax name => constructor.Parameters.Any(parameter => parameter.Name == name.Identifier.ValueText),
        PostfixUnaryExpressionSyntax { Operand: var operand } => IsNothing(operand, constructor),
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.NullLiteralExpression) || literal.IsKind(SyntaxKind.DefaultLiteralExpression) || string.IsNullOrWhiteSpace(literal.Token.ValueText),
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty", Expression: PredefinedTypeSyntax } => true,
        _ => false,
    };

    private static bool TakesText(IMethodSymbol constructor) => constructor.Parameters.Any(IsText);
}
