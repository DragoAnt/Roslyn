using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Analyzers;

/// <summary>DA0006: who sorts text says how.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SortedTextAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0006";

    /// <summary>The property of a finding that names what the fix passes; a finding without it has no fix.</summary>
    public const string Fix = "fix";

    private const string Comparer = "StringComparer.Ordinal";
    private const string Comparison = "StringComparison.Ordinal";
    private const string Command = "dotnet format analyzers --diagnostics " + Id + " --severity warn";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "Who sorts text says how",
        messageFormat: "The order of this text depends on the language of the computer, because '{0}' is not told how to compare. Fix: {1}.",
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

            start.RegisterOperationAction(CheckCall, OperationKind.Invocation);
            start.RegisterOperationAction(CheckCreation, OperationKind.ObjectCreation);
            start.RegisterOperationAction(CheckCollection, OperationKind.CollectionExpression);
        });
    }

    private static void CheckCall(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!Methods.Contains(method.Name))
        {
            return;
        }

        if (method.ContainingType is { SpecialType: SpecialType.System_String })
        {
            // WHY: CA1310 says the same about these two, but it is off by default.
            if (method.Parameters.Length == (method.IsStatic ? 2 : 1)
                && method.Parameters.All(parameter => parameter.Type.SpecialType == SpecialType.System_String)
                && !Cultures.IsReportedBy("CA1310", context.Compilation, call.Syntax.SyntaxTree, context.CancellationToken))
            {
                Report(context, method.Name, isTuple: false, Comparison, method.IsStatic ? $"pass {Comparison}" : $"call string.Compare with {Comparison}");
            }
        }
        else if (method.ContainingType is { } type && IsSorter(type, method.Name) && Key(method) is { } key && SortsText(key, out var isTuple) && !IsToldHow(call.Arguments))
        {
            Report(context, method.Name, isTuple, Comparer);
        }
    }

    private static void CheckCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Type is INamedTypeSymbol type && IsSortedText(type, out var isTuple) && !IsToldHow(creation.Arguments))
        {
            Report(context, type.Name, isTuple, Comparer);
        }
    }

    private static void CheckCollection(OperationAnalysisContext context)
    {
        // WHY: only C# 15 can give a collection expression a comparer, as [with(StringComparer.Ordinal), ...], so there is no fix that always compiles.
        var collection = (ICollectionExpressionOperation)context.Operation;
        if (collection.Type is INamedTypeSymbol type
            && (IsSortedText(type, out var isTuple) || (FullName(type) == "System.Collections.Immutable.ImmutableSortedSet" && SortsText(type.TypeArguments[0], out isTuple)))
            && (collection.Syntax as CollectionExpressionSyntax)?.Elements.FirstOrDefault()?.ToString().StartsWith("with(", StringComparison.Ordinal) != true)
        {
            Report(context, type.Name, isTuple, fix: null, $"create it with {Comparer}");
        }
    }

    private static bool IsSortedText(INamedTypeSymbol type, out bool isTuple)
    {
        isTuple = false;
        return type.Arity > 0 && type.Name.StartsWith("Sorted", StringComparison.Ordinal) && Collections.Contains(FullName(type)) && SortsText(type.TypeArguments[0], out isTuple);
    }

    // WHY: ImmutableArray.Create sorts nothing, and ImmutableSortedSet.Create does.
    private static bool IsSorter(INamedTypeSymbol type, string method) =>
        Sorters.Contains(FullName(type)) && (!method.StartsWith("Create", StringComparison.Ordinal) || type.Name.StartsWith("ImmutableSorted", StringComparison.Ordinal));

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
        isTuple = key is INamedTypeSymbol { IsTupleType: true } tuple && tuple.TupleElements.Any(element => element.Type.SpecialType == SpecialType.System_String);
        return isTuple || key.SpecialType == SpecialType.System_String;
    }

    private static bool IsToldHow(ImmutableArray<IArgumentOperation> arguments) => arguments.Any(argument => IsComparer(argument.Parameter?.OriginalDefinition.Type) && !IsNull(argument.Value));

    private static bool IsComparer(ITypeSymbol? type) => type switch
    {
        ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(IsComparer),
        _ => type?.Name is "IComparer" or "Comparison",
    };

    private static bool IsNull(IOperation value) =>
        value is IDefaultValueOperation || value.ConstantValue is { HasValue: true, Value: null } || (value is IConversionOperation conversion && IsNull(conversion.Operand));

    private static void Report(OperationAnalysisContext context, string name, bool isTuple, string? fix, string? advice = null)
    {
        var operation = context.Operation;
        if (operation.Syntax.SyntaxTree is not { } tree || (context.IsGeneratedCode && IsBuildOutput(tree.FilePath)) || Cultures.IsInExpressionTree(operation))
        {
            return;
        }

        // WHY: orderby in a query has no place for a comparer, there is no comparer for a tuple, and a?.CompareTo(b) is null when a is, but string.Compare is not.
        var canFix = fix is not null && !isTuple && operation.Syntax switch
        {
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax } => name != "CompareTo",
            InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax => true,
            _ => false,
        };
        advice = isTuple ? $"sort by each part on its own, and pass {Comparer} for the text" : advice ?? $"pass {Comparer}";
        advice += canFix ? $". This does it for you: '{Command}'" : string.Empty;
        var start = operation.Syntax switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.SpanStart,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } => binding.Name.SpanStart,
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

    // WHY: what a source generator writes into obj comes from its author, and nobody can change it here.
    private static bool IsBuildOutput(string path) => !Path.IsPathRooted(path) || path.Split('/', '\\').Contains("obj", StringComparer.OrdinalIgnoreCase);

    private static string FullName(INamedTypeSymbol type) => type.ContainingType is null ? type.ContainingNamespace.ToDisplayString() + "." + type.Name : string.Empty;
}
