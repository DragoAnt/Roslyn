using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace DragoAnt.Analyzers;

/// <summary>DA0004: a result that can say that the call failed is looked at.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IgnoredResultAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string Id = "DA0004";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        title: "A result that can say 'failed' is looked at",
        messageFormat: "'{0}' returns '{1}', which can say that it failed, and nobody looks at it. Fix: check {2} and handle the failure, or write '_ =' in front if a failure does not matter here.",
        category: "Errors",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The call does not throw, so the code goes on as if it had worked.",
        helpLinkUri: "https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0004.md");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            // WHY: a test calls things to see what follows, and what follows is what it checks.
            if (TestProjects.Contain(start.Compilation))
            {
                return;
            }

            var results = new ResultTypes(start.Compilation);
            start.RegisterOperationAction(operation => Check(operation, results), OperationKind.ExpressionStatement);
        });
    }

    private static void Check(OperationAnalysisContext context, ResultTypes results)
    {
        // WHY: the value of a lambda goes to whoever runs it, for example to Assert.Throws.
        var statement = (IExpressionStatementOperation)context.Operation;
        if (!(statement.Syntax is ExpressionStatementSyntax || statement.Syntax.Parent is ArrowExpressionClauseSyntax)
            || results.Call(statement.Operation) is not { } call
            || results.Unwrap(call.Type) is not { } type)
        {
            return;
        }

        var options = context.Options.AnalyzerConfigOptionsProvider.GetOptions(statement.Syntax.SyntaxTree);
        if (results.WhatToCheck(type, options) is { } check && !IsHandedOn(call, results, options))
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(
                Rule, call.Syntax.GetLocation(), call.TargetMethod.Name, type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), check));
        }
    }

    // WHY: Save().OnFailure(Log) has looked at the result, and returns it only so that more calls can follow.
    private static bool IsHandedOn(IInvocationOperation call, ResultTypes results, AnalyzerConfigOptions options)
    {
        var receiver = call.Instance ?? (call.TargetMethod.IsExtensionMethod ? call.Arguments.FirstOrDefault()?.Value : null);
        return results.Unwrap(receiver?.Type) is { } type && results.WhatToCheck(type, options) is not null;
    }

    private sealed class ResultTypes(Compilation compilation)
    {
        private const string Setting = Id + ".result_types";

        private static readonly ImmutableHashSet<string> Names = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "Success", "Succeeded", "Successful", "IsSuccess", "IsSucceeded", "IsSuccessful", "IsSuccessStatusCode", "IsOk",
            "Failed", "IsFailed", "IsFailure", "IsError", "HasFailed", "IsValid");

        private readonly INamedTypeSymbol? task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        private readonly INamedTypeSymbol? valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        private readonly ConcurrentDictionary<ITypeSymbol, string?> properties = new(SymbolEqualityComparer.Default);
        private readonly ConcurrentDictionary<string, ImmutableHashSet<ISymbol?>> named = new(StringComparer.Ordinal);

        /// <summary>The call that gives the result: one of these on its task only says how to wait for it.</summary>
        public IInvocationOperation? Call(IOperation operation) => operation switch
        {
            IAwaitOperation awaited => Call(awaited.Operation),
            IConditionalAccessOperation conditional => Call(conditional.WhenNotNull),
            IInvocationOperation { TargetMethod.Name: "ConfigureAwait" or "WaitAsync" or "AsTask" or "Preserve", Instance: { Type: INamedTypeSymbol type } waited } when IsTask(type) => Call(waited),
            IInvocationOperation call => call,
            _ => null,
        };

        /// <summary>What a call gives once it is awaited.</summary>
        public INamedTypeSymbol? Unwrap(ITypeSymbol? type) =>
            type is not INamedTypeSymbol result ? null
            : IsTask(result) ? result.TypeArguments[0] as INamedTypeSymbol
            : result;

        /// <summary>What says whether the call worked; <see langword="null"/> for a type that does not say it.</summary>
        public string? WhatToCheck(INamedTypeSymbol type, AnalyzerConfigOptions options) =>
            properties.GetOrAdd(type.OriginalDefinition, static original => Property(original)) is { } property ? $"'{property}'"
            : options.TryGetValue(Setting, out var names) && WithParents(type).Any(named.GetOrAdd(names, Resolve).Contains) ? "it"
            : null;

        private bool IsTask(INamedTypeSymbol type) => Is(type, task) || Is(type, valueTask);

        private static bool Is(INamedTypeSymbol type, INamedTypeSymbol? definition) => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, definition);

        private static string? Property(ITypeSymbol type) =>
            WithParents(type).Any(ThrowsAnyway) ? null
            : WithParents(type).SelectMany(parent => parent.GetMembers()).FirstOrDefault(member =>
                !member.IsStatic
                && Names.Contains(member.Name)
                && member is IPropertySymbol { GetMethod: not null, Type.SpecialType: SpecialType.System_Boolean } or IFieldSymbol { Type.SpecialType: SpecialType.System_Boolean }
                && member.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal)?.Name;

        // WHY: the clients of Azure throw when a call fails, and only a caller who asked for it gets a response with IsError.
        private static bool ThrowsAnyway(ITypeSymbol type) => type is { Name: "Response", ContainingNamespace: { Name: "Azure", ContainingNamespace.IsGlobalNamespace: true } };

        private static IEnumerable<ITypeSymbol> WithParents(ITypeSymbol type)
        {
            for (var parent = type; parent is not null; parent = parent.BaseType)
            {
                yield return parent.OriginalDefinition;
            }

            foreach (var parent in type.AllInterfaces)
            {
                yield return parent.OriginalDefinition;
            }
        }

        private ImmutableHashSet<ISymbol?> Resolve(string names) =>
            names.Split(',').SelectMany(name => compilation.GetTypesByMetadataName(name.Trim())).ToImmutableHashSet<ISymbol?>(SymbolEqualityComparer.Default);
    }
}
