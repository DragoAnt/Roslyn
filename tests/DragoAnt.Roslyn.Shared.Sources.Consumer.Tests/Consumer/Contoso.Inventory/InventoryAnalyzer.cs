using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Contoso.Inventory;

/// <summary>Names every call of a method of another assembly, and where that assembly came from.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InventoryAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new("CTI001", "Call", "{0}", "Inventory", DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor Fault = new(
        "CTI900", "The inventory is not complete", "{0} faults, the first: {1}", "Inventory", DiagnosticSeverity.Warning, true,
        customTags: [WellKnownDiagnosticTags.CompilationEnd, WellKnownDiagnosticTags.NotConfigurable]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule, Fault];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            var root = BuildProperties.Get(options, "MSBuildProjectDirectory");
            var file = BuildProperties.Get(options, "ContosoInventoryFile");
            var faults = new FaultLog(root);
            var calls = new ConcurrentBag<Call>();
            var packages = PackageMap.Read(start.Options.AdditionalFiles, start.CancellationToken);
            start.RegisterOperationAction(
                faults.GuardOperation("a call", c =>
                {
                    var assembly = ((IInvocationOperation)c.Operation).TargetMethod.ContainingAssembly;
                    var call = new Call(
                        SiteHelpers.GetRelativePath(root, c.Operation.Syntax.SyntaxTree.FilePath), SiteHelpers.GetMemberName(c.ContainingSymbol), packages.Find(assembly));
                    calls.Add(call);
                    c.ReportDiagnostic(Diagnostic.Create(
                        Rule, c.Operation.Syntax.GetLocation(), $"{call.Member} in {call.File} calls {assembly.Name} of [{call.Origin?.Name} {call.Origin?.Version}]"));
                }),
                OperationKind.Invocation);
            start.RegisterCompilationEndAction(end =>
            {
                if (file is not null)
                {
                    faults.Try("the document", () => DocumentFile.Write(file, Write(calls)));
                }

                faults.Report(end, Fault);
            });
        });
    }

    private static string Write(ConcurrentBag<Call> calls)
    {
        var json = new JsonTextWriter().WriteStartObject().WriteStartArray("from");
        foreach (var name in calls.Select(call => call.Origin?.Name).OrderBy(name => name, StringComparer.Ordinal))
        {
            json.WriteStringValue(name);
        }

        return json.WriteEndArray().WriteEndObject().ToJson();
    }

    private sealed record Call(string? File, string? Member, PackageMap.Origin? Origin);
}
