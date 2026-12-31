using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Analyzers;

/// <summary>What the rules about the language of the computer share.</summary>
internal static class Cultures
{
    /// <summary>Whether the project runs without cultures, so that every computer gives the same text and the same order.</summary>
    public static bool AreOff(AnalyzerOptions options) =>
        options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.InvariantGlobalization", out var off)
        && string.Equals(off, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a null is written here. Where a comparer or a culture is expected, it means the language of the computer.</summary>
    public static bool IsNull(IOperation value) =>
        value is IDefaultValueOperation || value.ConstantValue is { HasValue: true, Value: null } || (value is IConversionOperation conversion && IsNull(conversion.Operand));

    /// <summary>Whether the code is only data for a query: a database runs it, with its own order and its own texts.</summary>
    public static bool IsInExpressionTree(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent.Type is INamedTypeSymbol { Name: "Expression", Arity: 1, ContainingNamespace: { Name: "Expressions", ContainingNamespace: { Name: "Linq", ContainingNamespace.Name: "System" } } }
                && parent is IConversionOperation or IDelegateCreationOperation)
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsInSystem(ISymbol symbol) => symbol.ContainingNamespace is { Name: "System", ContainingNamespace.IsGlobalNamespace: true };
}
