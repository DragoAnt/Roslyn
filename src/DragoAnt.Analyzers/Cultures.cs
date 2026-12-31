using System;
using System.Threading;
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

    /// <summary>Whether a rule of the .NET SDK, which is off by default, is a warning or an error in this file.</summary>
    public static bool IsReportedBy(string id, Compilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        var provider = compilation.Options.SyntaxTreeOptionsProvider;
        return (compilation.Options.SpecificDiagnosticOptions.TryGetValue(id, out var severity)
                || (provider is not null
                    && (provider.TryGetDiagnosticValue(tree, id, cancellationToken, out severity) || provider.TryGetGlobalDiagnosticValue(id, cancellationToken, out severity))))
            && severity is ReportDiagnostic.Warn or ReportDiagnostic.Error;
    }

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
