using System.Collections.Immutable;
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

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var root = BuildProperties.Get(start.Options.AnalyzerConfigOptionsProvider.GlobalOptions, "MSBuildProjectDirectory");
            var packages = PackageMap.Read(start.Options.AdditionalFiles, start.CancellationToken);
            start.RegisterOperationAction(
                c =>
                {
                    var assembly = ((IInvocationOperation)c.Operation).TargetMethod.ContainingAssembly;
                    var call = new Call(
                        SiteHelpers.GetRelativePath(root, c.Operation.Syntax.SyntaxTree.FilePath), SiteHelpers.GetMemberName(c.ContainingSymbol), packages.Find(assembly));
                    c.ReportDiagnostic(Diagnostic.Create(
                        Rule, c.Operation.Syntax.GetLocation(), $"{call.Member} in {call.File} calls {assembly.Name} of [{call.Origin?.Name} {call.Origin?.Version}]"));
                },
                OperationKind.Invocation);
        });
    }

    private sealed record Call(string? File, string? Member, PackageMap.Origin? Origin);
}
