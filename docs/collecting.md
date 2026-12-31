# An analyzer that collects data

Most analyzers complain. Some only write down what they see: which services a project calls, which packages it really uses. The compiler is the best place for that, because it knows the type behind every name. But it knows assemblies and no packages, and a collector must never stop a build. The part `Collecting` of [DragoAnt.Roslyn.Shared.Sources](./consuming.md) helps with both.

## The analyzer

This one lists every call into a package:

```csharp
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CallsAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Fault = new(
        "NWD900", "The list of calls is not complete", "{0} faults, the first: {1}", "Northwind", DiagnosticSeverity.Warning, true,
        customTags: [WellKnownDiagnosticTags.CompilationEnd, WellKnownDiagnosticTags.NotConfigurable]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Fault];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            if (BuildProperties.Get(options, "NorthwindCallsFile") is not { } file)
            {
                return;
            }

            var packages = PackageMap.Read(start.Options.AdditionalFiles, start.CancellationToken);
            var faults = new FaultLog(BuildProperties.Get(options, "MSBuildProjectDirectory"));
            var calls = new ConcurrentBag<string>();

            start.RegisterOperationAction(
                faults.GuardOperation("a call", c =>
                {
                    var from = packages.Find(((IInvocationOperation)c.Operation).TargetMethod.ContainingAssembly);
                    if (from is not null)
                    {
                        calls.Add($"{SiteHelpers.GetMemberName(c.ContainingSymbol)} calls {from.Name} {from.Version}");
                    }
                }),
                OperationKind.Invocation);

            start.RegisterCompilationEndAction(end =>
            {
                faults.Try("the document", () => DocumentFile.Write(file, Write(calls)));
                faults.Report(end, Fault);
            });
        });
    }

    private static string Write(ConcurrentBag<string> calls)
    {
        var json = new JsonTextWriter().WriteStartObject().WriteStartArray("calls");
        foreach (var call in calls.OrderBy(call => call, System.StringComparer.Ordinal))
        {
            json.WriteStringValue(call);
        }

        return json.WriteEndArray().WriteEndObject().ToJson();
    }
}
```

- **Without the property nothing runs.** An editor runs your analyzer after every key, and only a build should write.
- **`FaultLog` catches what the callbacks throw** and reports it once. Without it, one mistake in the analyzer is an `AD0001`. The tag `NotConfigurable` keeps its warning a warning when a project treats warnings as errors.
- **`DocumentFile` writes the whole file or none.** The rule against files in analyzers (`RS1035`) is there because the result of an analyzer must depend only on the compilation. A file that is only written keeps to that. The error log of the compiler is the way without a file, but with it the compiler runs every rule that is switched off too, and that takes time.
- **Sort what you write.** Callbacks run at the same time in any order, so without it the file changes with every build.

## The package

The project that makes your package asks for the map of packages and brings its own targets file:

```xml
<PropertyGroup>
  <DragoAntRoslynSharedParts>Common;Collecting</DragoAntRoslynSharedParts>
  <DragoAntRoslynPackPackageMap>true</DragoAntRoslynPackPackageMap>
</PropertyGroup>
<ItemGroup>
  <None Include="Northwind.Calls.targets" Pack="true" PackagePath="build/" />
</ItemGroup>
```

`DragoAntRoslynPackPackageMap` puts `AnalyzerPackageMap.targets` into the `build` folder of your package. Your targets file, with the name of your package, imports it:

```xml
<Project>
  <Import Project="AnalyzerPackageMap.targets" />
  <PropertyGroup Condition="'$(DesignTimeBuild)'!='true'">
    <AnalyzerPackageMap>true</AnalyzerPackageMap>
    <NorthwindCallsFile>$([MSBuild]::NormalizePath('$(MSBuildProjectDirectory)', '$(IntermediateOutputPath)', 'northwind-calls.json'))</NorthwindCallsFile>
  </PropertyGroup>
  <ItemGroup>
    <CompilerVisibleProperty Include="NorthwindCallsFile;MSBuildProjectDirectory" />
    <CustomAdditionalCompileOutputs Include="$(NorthwindCallsFile)" />
  </ItemGroup>
</Project>
```

- `IntermediateOutputPath` gives each project and each framework a file of its own. The path must be a full one: the compiler has no project folder.
- `CustomAdditionalCompileOutputs` makes an up to date project compile again when the file is gone.
- `AnalyzerPackageMap` writes `analyzer-packages.tsv` before the compile and gives it to the analyzers, where `PackageMap` reads it.

## Test it

`AnalyzerRun` of [DragoAnt.Roslyn.Testing](./testing.md#analyzers-that-collect-data) runs the analyzer over projects in memory, `BuildFolder` runs a real build with your targets.
