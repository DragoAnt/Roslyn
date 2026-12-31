# Write a rule of your own

The complete code of the rule in [An agent repairs what it can see](./rules-for-agents.md#write-your-own-in-an-evening), to copy and change. It reports a test that waits for a fixed time, `await Task.Delay(500)`, and hopes that the work is done by then.

You need the .NET 10 SDK or newer, because the project uses its compiler, Roslyn 5.0. Start in the root of your repository, or in an empty folder: the name of each file stands above its code.

## The project

`tools/Team.Analyzers/Team.Analyzers.csproj` holds the rule and nothing else. [DragoAnt.Roslyn.Shared.Sources](./consuming.md) brings the small helpers that every analyzer needs:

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
    <PackageReference Include="DragoAnt.Roslyn.Shared.Sources" Version="1.2.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## The rule

`tools/Team.Analyzers/FixedWaitAnalyzer.cs` looks at every number and asks: is this the length of a wait? A wait inside a loop is fine, because the loop checks and waits again:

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
        var isInLoop = number.Ancestors().Any(node =>
            node is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax);
        if (isWait && !isInLoop)
        {
            context.ReportDiagnostic(DiagnosticHelpers.Create(Rule, number.GetLocation(), number.Token.ValueText));
        }
    }
}
```

What it does not see:

- `Task.Delay(Wait)` with a constant, `Task.Delay(5 * 100)` and `Task.Delay(TimeSpan.FromSeconds(1))`: there the number is not the argument itself.
- A loop that only waits and checks nothing. Any loop is good enough for this rule, so it is also the cheap way around it.

We did not measure this rule. [Do that](./rules-for-agents.md#noise-is-worse-with-an-agent) before you make it an error, and add what you meet.

## The test

`tests/Team.Analyzers.Tests/Team.Analyzers.Tests.csproj` uses xUnit v3, where a test project is a program, and [DragoAnt.Roslyn.Testing](./testing.md):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" Version="4.0.4" />
    <PackageReference Include="DragoAnt.Roslyn.Testing" Version="1.2.0" />
    <ProjectReference Include="../../tools/Team.Analyzers/Team.Analyzers.csproj" />
    <Using Include="Xunit" />
  </ItemGroup>
</Project>
```

`tests/Team.Analyzers.Tests/FixedWaitTests.cs` runs the rule over a few lines of code. `RunAsync` returns the number of findings, and `RunBrokenAsync` proves that half a file in an editor does not crash the rule:

```csharp
using DragoAnt.Roslyn.Testing;

public sealed class FixedWaitTests
{
    [Theory]
    [InlineData("await Task.Delay(500);", 1)]
    [InlineData("System.Threading.Thread.Sleep(500);", 1)]
    [InlineData("while (!shipped) { await Task.Delay(50); }", 0)]
    [InlineData("foreach (var attempt in new int[9]) { if (shipped) break; await Task.Delay(50); }", 0)]
    public async Task Only_a_fixed_wait_is_reported(string statement, int findings)
    {
        var code = $$"""
            using System.Threading.Tasks;
            class OrderTests { bool shipped = false; async Task Ships() { await Task.Yield(); {{statement}} } }
            """;
        var stop = TestContext.Current.CancellationToken;

        Assert.Equal(findings, await RuleHunt.RunAsync(new FixedWaitAnalyzer(), fix: null, code, cancellationToken: stop));
        await RuleHunt.RunBrokenAsync(new FixedWaitAnalyzer(), fix: null, code, cancellationToken: stop);
    }
}
```

```sh
dotnet run --project tests/Team.Analyzers.Tests
```

## Switch it on

You need no package. Put this line into an `ItemGroup` of each test project that the rule should look at, and the next build has the rule:

```xml
<ProjectReference Include="../../tools/Team.Analyzers/Team.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

It is not the reference of the test above, and the two do different things:

| Reference | Who gets the rule |
| --- | --- |
| `<ProjectReference Include="..." />` | your code: the test can write `new FixedWaitAnalyzer()`, and the compiler does not run the rule |
| with `OutputItemType="Analyzer" ReferenceOutputAssembly="false"` | the compiler: it runs the rule, and your code cannot see the class (`CS0246`) |

The rule is a warning, and a warning does not fail the build. When you trust it, make it an error in an `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.TEAM001.severity = error
```

## A code fix, or none

This rule has none. What to wait for is another thing in every test, so no tool can write it. This command changes nothing:

```sh
dotnet format analyzers tests/Orders.Tests --diagnostics TEAM001 --severity warn
```

It prints this, and exits with code 0:

```text
Unable to fix TEAM001. No associated code fix found.
```

Write a code fix when the right answer is always the same:

- It goes into a second project, because it needs `Microsoft.CodeAnalysis.CSharp.Workspaces`, and an analyzer may not use that. [Which parts of the shared sources it gets](./consuming.md#reference-it).
- [`SortedTextCodeFix.cs`](../src/DragoAnt.CodeFixes/SortedTextCodeFix.cs) is one to read: it passes `StringComparer.Ordinal` to what [DA0006](./rules/DA0006.md) reports.
- Give it to `RunAsync` in place of `fix: null`. The hunt then also checks that the fix changes something, and that a second run changes nothing more.
- Name the command in the message of the rule: `dotnet format analyzers --diagnostics TEAM002 --severity warn`. An agent can run what it reads there.
