# Write a rule of your own

The complete code of the rule in [The agent reads every warning](./rules-for-agents.md#write-your-own-in-an-evening), to copy and change. It reports a test that waits for a fixed time, `await Task.Delay(500)`, and hopes that the work is done by then.

## The project

The rule lives in a project of its own, `tools/Team.Analyzers`. [DragoAnt.Roslyn.Shared.Sources](./consuming.md) brings the small helpers that every analyzer needs:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
    <!-- RS2008 asks for release notes of the rules. They are for a rule that you publish. -->
    <NoWarn>$(NoWarn);RS2008</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="5.0.0" PrivateAssets="all" />
    <PackageReference Include="DragoAnt.Roslyn.Shared.Sources" Version="1.1.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## The rule

A wait inside a loop is fine, because the loop asks again:

```csharp
using System.Collections.Immutable;
using System.Linq;
using DragoAnt.Roslyn.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FixedWaitAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "TEAM001",
        "A test does not wait for a fixed time",
        "This test waits {0} ms and hopes that the work is done by then. Fix: await the work itself, or ask for the result in a loop with a timeout. A larger number is not a fix.",
        "Tests",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Check, SyntaxKind.NumericLiteralExpression);
    }

    private static void Check(SyntaxNodeAnalysisContext context)
    {
        var number = (LiteralExpressionSyntax)context.Node;
        var isWait = SyntaxHelpers.GetTargetParameter(context.SemanticModel, number)?.ContainingSymbol
            is { Name: "Delay", ContainingType.Name: "Task" } or { Name: "Sleep", ContainingType.Name: "Thread" };
        if (isWait && !number.Ancestors().Any(node => node is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax))
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, number.GetLocation(), number.Token.ValueText));
        }
    }
}
```

It misses `Task.Delay(TimeSpan.FromSeconds(1))`. Add that when you meet it.

## The test

The test needs xUnit and [DragoAnt.Roslyn.Testing](./testing.md). `RunAsync` returns the number of findings, and `RunBrokenAsync` proves that half a file in an editor does not crash the rule:

```csharp
using DragoAnt.Roslyn.Testing;

public sealed class FixedWaitTests
{
    [Theory]
    [InlineData("await Task.Delay(500);", 1)]
    [InlineData("System.Threading.Thread.Sleep(500);", 1)]
    [InlineData("while (!shipped) { await Task.Delay(50); }", 0)]
    public async Task Only_a_fixed_wait_is_reported(string statement, int findings)
    {
        var code = $$"""
            using System.Threading.Tasks;
            class OrderTests { bool shipped = false; async Task Ships() { await Task.Yield(); {{statement}} } }
            """;

        Assert.Equal(findings, await RuleHunt.RunAsync(new FixedWaitAnalyzer(), fix: null, code));
        await RuleHunt.RunBrokenAsync(new FixedWaitAnalyzer(), fix: null, code);
    }
}
```

## Switch it on

You need no package. Reference the project from your test projects, and the next build has the rule:

```xml
<ProjectReference Include="../../tools/Team.Analyzers/Team.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

## A fixer, or none

This rule has none. What to wait for is another thing in every test, so no tool can write it. `dotnet format analyzers tests/Orders.Tests --diagnostics TEAM001 --severity warn` changes nothing, prints this, and ends with 0:

```text
Unable to fix TEAM001. No associated code fix found.
```

Write a fixer when the right answer is always the same:

- It goes into a second project, because it needs `Microsoft.CodeAnalysis.CSharp.Workspaces`, and an analyzer may not use that. [Which parts of the shared sources it gets](./consuming.md#reference-it).
- [`SortedTextCodeFix.cs`](../src/DragoAnt.CodeFixes/SortedTextCodeFix.cs) is one to read: it passes `StringComparer.Ordinal` to what [DA0006](./rules/DA0006.md) reports.
- Give it to `RunAsync` in place of `fix: null`. The hunt then also checks that the fix changes something, and that a second run changes nothing more.
- Name the command in the message of the rule: `dotnet format analyzers --diagnostics TEAM002 --severity warn`. An agent runs what it reads there.
