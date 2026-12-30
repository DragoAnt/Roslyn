using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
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
            && !SaysItself(constructor.ContainingType, saysNothing, context.CancellationToken))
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
        creation.Constructor!.Parameters.Length == 0
        || (creation.Constructor.Parameters.Length == 1
            && creation.Constructor.Parameters[0].Type.SpecialType == SpecialType.System_String
            && creation.Arguments.All(argument => argument is { ArgumentKind: ArgumentKind.Explicit, Value.ConstantValue: { HasValue: true, Value: var message } }
                && string.IsNullOrWhiteSpace(message as string)));

    // WHY: a type of this project may override Message, give its own text to base, or have no place for one.
    private static bool SaysItself(INamedTypeSymbol type, ImmutableHashSet<ISymbol?> saysNothing, CancellationToken cancellationToken)
    {
        if (saysNothing.Contains(type))
        {
            return false;
        }

        if (!type.InstanceConstructors.Any(TakesText))
        {
            return true;
        }

        for (var parent = type; parent is not null && !saysNothing.Contains(parent); parent = parent.BaseType)
        {
            if (parent.DeclaringSyntaxReferences.IsEmpty
                || parent.GetMembers("Message").Any(member => member.IsOverride)
                || parent.InstanceConstructors.FirstOrDefault(constructor => constructor.Parameters.IsEmpty) is not { } without
                || GivesTextToBase(without, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TakesText(IMethodSymbol constructor) => constructor.Parameters.Any(parameter => parameter.Type.SpecialType == SpecialType.System_String);

    private static bool GivesTextToBase(IMethodSymbol constructor, CancellationToken cancellationToken) =>
        constructor.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellationToken)).Any(syntax => syntax switch
        {
            ConstructorDeclarationSyntax { Initializer.ArgumentList.Arguments.Count: > 0 } => true,
            TypeDeclarationSyntax { BaseList.Types: var types } => types.OfType<PrimaryConstructorBaseTypeSyntax>().Any(parent => parent.ArgumentList.Arguments.Count > 0),
            _ => false,
        });
}
