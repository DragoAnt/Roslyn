using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>DA0006: sorting text names a comparer.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SortedTextAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0006";

    /// <summary>The property of a finding that names what the fix writes; a finding without it has no fix.</summary>
    public const string Fix = "fix";

    private const string Comparer = "StringComparer.Ordinal";
    private const string Comparison = "StringComparison.Ordinal";
    private const string Method = "string.CompareOrdinal";
    private const string Command = "dotnet format analyzers --diagnostics " + Id + " --severity warn";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "Sorting text names a comparer",
        messageFormat: "The order of this text depends on the culture of the computer, because '{0}' is not told how to compare: 'ch' comes after 'h' on a Czech one. Fix: {1}.",
        category: "Culture",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Generated code, a hash or a file comes out in another order on another computer, and nobody changed anything.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0006.md");

    private static readonly ImmutableHashSet<string> Methods = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Order", "OrderDescending", "Sort", "ToImmutableSortedSet", "ToImmutableSortedDictionary",
        "Create", "CreateRange", "CreateBuilder", "Compare", "CompareTo");

    // WHY: Queryable is not here, because a database sorts what it returns.
    private static readonly ImmutableHashSet<string> Sorters = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.Linq.Enumerable", "System.Linq.ParallelEnumerable", "System.Linq.AsyncEnumerable", "System.Array", "System.MemoryExtensions", "System.Collections.Generic.List",
        "System.Collections.Immutable.ImmutableSortedSet", "System.Collections.Immutable.ImmutableSortedDictionary", "System.Collections.Immutable.ImmutableArray", "System.Collections.Immutable.ImmutableList");

    private static readonly ImmutableHashSet<string> Collections = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.Collections.Generic.SortedSet", "System.Collections.Generic.SortedDictionary", "System.Collections.Generic.SortedList");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        // WHY: the template of a source generator is a generated file, and its order goes into the code of every user.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (Cultures.AreOff(start.Options))
            {
                return;
            }

            var output = new GeneratorOutput(start.Options);
            start.RegisterOperationAction(operation => CheckCall(operation, output), OperationKind.Invocation);
            start.RegisterOperationAction(operation => CheckReference(operation, output), OperationKind.MethodReference);
            start.RegisterOperationAction(operation => CheckCreation(operation, output), OperationKind.ObjectCreation);
            start.RegisterOperationAction(operation => CheckCollection(operation, output), OperationKind.CollectionExpression);
        });
    }

    private static void CheckCall(OperationAnalysisContext context, GeneratorOutput output)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!Methods.Contains(method.Name))
        {
            return;
        }

        if (method.ContainingType is { SpecialType: SpecialType.System_String })
        {
            // WHY: CA1310 says the same about these, but it is off by default, and nothing here tells whether it runs.
            if (UsesLanguage(method))
            {
                var ignoresCase = call.Arguments.FirstOrDefault(argument => argument.Parameter?.Type.SpecialType == SpecialType.System_Boolean)?.Value.ConstantValue;
                var comparison = ignoresCase is { Value: true } ? Comparison + "IgnoreCase" : Comparison;
                Report(context, output, method.Name, isTuple: false, ignoresCase is { HasValue: false } ? null : comparison, method.IsStatic ? $"pass {comparison}" : $"call string.Compare with {Comparison}");
            }
        }
        else if (method.ContainingType is { } type && IsSorter(type, method.Name) && Key(method) is { } key && SortsText(key, out var isTuple) && !IsToldHow(call.Arguments) && !IsFromBuilder(method))
        {
            Report(context, output, method.Name, isTuple, Comparer);
        }
    }

    // WHY: list.Sort(string.Compare) hands over the comparison that asks the language of the computer.
    private static void CheckReference(OperationAnalysisContext context, GeneratorOutput output)
    {
        var method = ((IMethodReferenceOperation)context.Operation).Method;
        if (method.ContainingType is { SpecialType: SpecialType.System_String } && UsesLanguage(method) && context.Operation.Parent is IDelegateCreationOperation)
        {
            var isPair = method is { IsStatic: true, Parameters.Length: 2 };
            Report(context, output, method.Name, isTuple: false, isPair ? Method : null, isPair ? $"pass {Method}" : $"call string.Compare with {Comparison}");
        }
    }

    private static void CheckCreation(OperationAnalysisContext context, GeneratorOutput output)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type is INamedTypeSymbol type && IsSortedText(type, out var isTuple) && !IsToldHow(creation.Arguments))
        {
            Report(context, output, type.Name, isTuple, Comparer);
        }
    }

    private static void CheckCollection(OperationAnalysisContext context, GeneratorOutput output)
    {
        // WHY: only C# 15 can give a collection expression a comparer, as [with(StringComparer.Ordinal), ...], so there is no fix that always compiles.
        var collection = (ICollectionExpressionOperation)context.Operation;
        if (collection.Type is INamedTypeSymbol type
            && (IsSortedText(type, out var isTuple) || (FullName(type) == "System.Collections.Immutable.ImmutableSortedSet" && SortsText(type.TypeArguments[0], out isTuple)))
            && (collection.Syntax as CollectionExpressionSyntax)?.Elements.FirstOrDefault()?.ToString().StartsWith("with(", StringComparison.Ordinal) != true)
        {
            Report(context, output, type.Name, isTuple, fix: null, $"create it with {Comparer}");
        }
    }

    /// <summary>Whether this method of <see langword="string"/> compares in the language of the computer.</summary>
    private static bool UsesLanguage(IMethodSymbol method) => method.Name switch
    {
        "Compare" => !method.Parameters.Any(parameter => parameter.Type.Name is "StringComparison" or "CultureInfo"),
        "CompareTo" => method.Parameters.Length == 1 && method.Parameters[0].Type.SpecialType == SpecialType.System_String,
        _ => false,
    };

    private static bool IsSortedText(INamedTypeSymbol type, out bool isTuple)
    {
        isTuple = false;
        return type.Arity > 0 && type.Name.StartsWith("Sorted", StringComparison.Ordinal) && Collections.Contains(FullName(type)) && SortsText(type.TypeArguments[0], out isTuple);
    }

    // WHY: ImmutableArray.Create sorts nothing, and ImmutableSortedSet.Create does.
    private static bool IsSorter(INamedTypeSymbol type, string method) =>
        Sorters.Contains(FullName(type)) && (!method.StartsWith("Create", StringComparison.Ordinal) || type.Name.StartsWith("ImmutableSorted", StringComparison.Ordinal));

    // WHY: a builder keeps the comparer it was created with, and a builder without one is a finding where it is created.
    private static bool IsFromBuilder(IMethodSymbol method) => (method.ReducedFrom ?? method).Parameters.FirstOrDefault()?.Type.Name == "Builder";

    private static ITypeSymbol? Key(IMethodSymbol method)
    {
        // WHY: Sort of a list or an immutable array sorts the items of its type, and has no type of its own.
        var (names, types) = method.Arity > 0 ? (method.TypeParameters, method.TypeArguments) : (method.ContainingType.TypeParameters, method.ContainingType.TypeArguments);
        for (var index = 0; index < names.Length; index++)
        {
            if (names[index].Name == "TKey")
            {
                return types[index];
            }
        }

        return types.FirstOrDefault();
    }

    /// <summary>Whether comparing two of these compares text: a string, or a tuple with one in it.</summary>
    private static bool SortsText(ITypeSymbol key, out bool isTuple)
    {
        var isText = key.SpecialType == SpecialType.System_String;
        isTuple = !isText && HasText(key);
        return isText || isTuple;
    }

    private static bool HasText(ITypeSymbol part) => part is INamedTypeSymbol type && type switch
    {
        { SpecialType: SpecialType.System_String } => true,
        { IsTupleType: true } => type.TupleElements.Any(element => HasText(element.Type)),
        { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } => HasText(type.TypeArguments[0]),
        { Name: "Tuple", Arity: > 0 } => Cultures.IsInSystem(type) && type.TypeArguments.Any(HasText),
        _ => false,
    };

    private static bool IsToldHow(ImmutableArray<IArgumentOperation> arguments) => arguments.Any(argument => IsComparer(argument.Parameter?.OriginalDefinition.Type) && !Cultures.IsNull(argument.Value));

    private static bool IsComparer(ITypeSymbol? type) => type switch
    {
        ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(IsComparer),
        _ => type?.Name is "IComparer" or "Comparison",
    };

    private static void Report(OperationAnalysisContext context, GeneratorOutput output, string name, bool isTuple, string? fix, string? advice = null)
    {
        var operation = context.Operation;
        if (operation.Syntax.SyntaxTree is not { } tree || Cultures.IsInExpressionTree(operation))
        {
            return;
        }

        // WHY: what a source generator writes comes from its author, and nobody can change it here. The template in the source is looked at.
        var isOutput = context.IsGeneratedCode && output.Has(tree.FilePath);
        if (isOutput && !GeneratorOutput.IsFromRazor(tree, operation.Syntax.Span))
        {
            return;
        }

        // WHY: orderby in a query has no place for a comparer, there is no comparer for a tuple, and #if can hide another half of the call.
        // a?.CompareTo(b) and a?.Name.CompareTo(b) are null when a is, but string.Compare is not. Only such a call starts with its '.' or '['.
        var canFix = fix is not null && !isTuple && !isOutput && operation.Syntax switch
        {
            _ when operation is IMethodReferenceOperation => true,
            InvocationExpressionSyntax call => !call.ContainsDirectives && !(name == "CompareTo" && call.GetFirstToken().Kind() is SyntaxKind.DotToken or SyntaxKind.OpenBracketToken),
            BaseObjectCreationExpressionSyntax creation => !creation.ContainsDirectives,
            _ => false,
        };

        // WHY: the fix compiles its change first and can still say no, so the message promises nothing. And dotnet format does not touch generated files.
        advice = isTuple ? $"sort by each part on its own, and pass {Comparer} for the text" : advice ?? $"pass {Comparer}";
        advice += canFix && !context.IsGeneratedCode ? $", or try '{Command}'" : string.Empty;
        var start = operation.Syntax switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.SpanStart,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } => binding.Name.SpanStart,
            MemberAccessExpressionSyntax access when operation is IMethodReferenceOperation => access.Name.SpanStart,
            _ => operation.Syntax.SpanStart,
        };
        var end = operation.Syntax switch
        {
            BaseObjectCreationExpressionSyntax { Initializer: { } initializer } => initializer.OpenBraceToken.GetPreviousToken().Span.End,
            _ => operation.Syntax.Span.End,
        };

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            Location.Create(tree, TextSpan.FromBounds(start, end)),
            canFix ? ImmutableDictionary<string, string?>.Empty.Add(Fix, fix) : null,
            name,
            advice));
    }

    private static string FullName(INamedTypeSymbol type) => type.ContainingType is null ? type.ContainingNamespace.ToDisplayString() + "." + type.Name : string.Empty;
}
