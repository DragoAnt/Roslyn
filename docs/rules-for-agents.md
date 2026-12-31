# The agent reads every warning

One of our source generators copies the default value of a parameter into the code it writes. Reduced to one line:

```csharp
var literal = parameter.ExplicitDefaultValue.ToString();
```

On a German PC, `double ratio = 10.01` came out as `double ratio = 10,01`, and that does not compile. .NET has a well-known rule for this mistake, CA1305, and in this repository it was an error. It said nothing. The rule looks for a `ToString` that also takes a culture. `double` has one, but `ExplicitDefaultValue` is an `object`, and `object` has none.

A person writes that line too. But an agent writes code faster than anybody reviews it, so it pays to ask which mistakes a machine can catch, and what the machine should say.

## What an agent gets wrong

**It does not compile.** The agent invents a method, or a package:

```csharp
builder.Services.AddSmartRetries(); // CS1061: there is no such method
```

The compiler stops the method. The restore stops the package, unless somebody has registered the invented name. A lint is not a cure for this, although static checks do find a part of it. [One study](https://arxiv.org/abs/2604.07755) says: "static analysis tools can detect 16-70% of all errors, and 14-85% of library hallucinations, with performance varying by LLM and dataset."

**It compiles and is wrong.** The build is green, and so is every test on your PC:

```csharp
var line = $"{name};{price}"; // 10.01 here, 10,01 on a German server
```

CA1305 does not see this one either.

**It hides.** Something was in the way of a green build, and now nobody sees it:

```csharp
try { Save(order); } catch { } // the order is gone, and nobody knows
```

A `#pragma` without a reason and a result that nobody looks at do the same. A lint is for the second and the third group.

## Why the build, and not a text file

You can write "never swallow an exception" into `AGENTS.md`. The agent reads it at the start, and in a long task it gets lost. The build does not forget. It answers each time, names the line, and says what to do. The answer is yes or no, so there is nothing to discuss. Anthropic gives [the same advice](https://code.claude.com/docs/en/best-practices): "If you give it something that comes back pass or fail, Claude can close that loop itself."

```mermaid
flowchart LR
    agent[Agent changes code] --> build[dotnet build]
    build -->|finding| message["Message: the line, what is wrong, what to do"]
    message -->|fix| agent
    build -->|no finding| rest["Tests, then a person"]
```

## The message is a prompt

This one is true, and it helps nobody:

```text
Avoid Task.Delay in tests.
```

An agent removes the call, or writes `Thread.Sleep`. This one says what is wrong here, what to do, and which way out is closed:

```text
This test waits 500 ms and hopes that the work is done by then. Fix: await the work itself, or ask for the result in a loop with a timeout. A larger number is not a fix.
```

OpenAI does it [on purpose](https://openai.com/index/harness-engineering/): "Because the lints are custom, we write the error messages to inject remediation instructions into agent context."

## Write your own in an evening

Take a habit you have seen more than once. Here is one: a test fails now and then, the agent adds `await Task.Delay(500)`, and the test is green until the build server is busy.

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

This is the whole rule. A wait inside a loop is fine, because the loop asks again:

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

It misses `Task.Delay(TimeSpan.FromSeconds(1))`. Add that when you meet it.

You need no package to use it. Reference the project from your test projects, and the next build has the rule:

```xml
<ProjectReference Include="../../tools/Team.Analyzers/Team.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

## Noise is worse with an agent

A person shrugs at a false warning. An agent obeys it and changes good code. So measure a rule before you switch it on:

1. Run it over your repositories without changing them: put the `<Analyzer Include="..." />` into a file of its own and build with `-p:CustomAfterDirectoryBuildTargets=<full path of that file>`.
2. Read every finding in shipped code and mark it: a real bug, or harmless.
3. Most are real: make it an error. Few are real: leave it off.
4. Take the real cases into a narrower rule, and measure again.

In our 12 repositories, two promising rules about culture gave 91 findings in shipped code and no real bug. A short list of forbidden calls gave 13 findings, and 10 of them were real. Google asks this of a new check: "[Produce less than 10% effective false positives](https://abseil.io/resources/swe-book/html/ch20.html)".

## Our rules

[DragoAnt.Analyzers](../src/DragoAnt.Analyzers/package.readme.md) has the habits that we met more than once. Each page has bad and good code, the corner cases and the limits.

| Rule | The habit | Bad | Good |
| --- | --- | --- | --- |
| [`DA0001`](./rules/DA0001.md) | a comment repeats the code | `// Take five items` | `// WHY: the order service rejects more than five.` |
| [`DA0002`](./rules/DA0002.md) | a warning is in the way, so it is switched off | `#pragma warning disable CA2000` | `#pragma warning disable CA2000 // the factory disposes it` |
| [`DA0003`](./rules/DA0003.md) | an error is in the way, so it is swallowed | `catch (Exception) { return null; }` | `catch (HttpRequestException error) { log.Write(error); return null; }` |
| [`DA0004`](./rules/DA0004.md) | a call can fail, and nobody asks | `orders.Cancel(id);` | `if (!orders.Cancel(id).Succeeded) { ... }` |
| [`DA0005`](./rules/DA0005.md) | an exception says nothing | `throw new InvalidOperationException();` | `throw new InvalidOperationException($"There is no user {id}");` |

## What a rule cannot do

A rule sees that a reason is there, not that it is true. It cannot say whether the feature is the one you asked for: that takes a test, and somebody who knows what was asked. And it cannot decide for you. When a finding needs a decision, the message should say so, and the agent should ask.

## Read more

- [Harness engineering](https://openai.com/index/harness-engineering/), Ryan Lopopolo, OpenAI: how a team works when agents write the code.
- [Using Linters to Direct Agents](https://factory.com/news/using-linters-to-direct-agents), Alvin Sng, Factory: architecture and boundaries as lint rules.
- [Lint and Types as Guardrails](https://stevekinney.com/courses/self-testing-ai-agents/lint-and-types-as-guardrails), Steve Kinney: how to write the messages.
- [Best practices for Claude Code](https://code.claude.com/docs/en/best-practices), Anthropic: how to give an agent a check it can run itself.
- [Software Engineering at Google, chapter 20](https://abseil.io/resources/swe-book/html/ch20.html), Caitlin Sadowski: static analysis that developers do not switch off.
- [arXiv 2604.07755](https://arxiv.org/abs/2604.07755): how many errors and invented library calls static analysis finds, and how many it does not.
- [arXiv 2406.10279](https://arxiv.org/abs/2406.10279), USENIX Security 2025: how often models name packages that do not exist.
- [Write your first analyzer and code fix](https://learn.microsoft.com/dotnet/csharp/roslyn-sdk/tutorials/how-to-write-csharp-analyzer-code-fix), Microsoft: the same evening in small steps, with an automatic fix.
- [A Roslyn analyzer against typographic characters](https://dev.to/carsten_riedel/ai-generated-code-brought-typography-into-my-repository-so-i-wrote-a-roslyn-analyzer-2p03), Carsten Riedel: another habit of agents, and the rule against it.
