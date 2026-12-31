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

You can write "never swallow an exception" into `AGENTS.md`. The agent reads it at the start, and we saw it get lost in long tasks. The build does not forget. It answers each time, names the line, and says what to do. The answer is yes or no, so there is nothing to discuss. Anthropic gives [the same advice](https://code.claude.com/docs/en/best-practices): "If you give it something that comes back pass or fail, Claude can close that loop itself."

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

The core of the rule is one method. It looks at every number: is it the time of a wait? A wait inside a loop is fine, because the loop asks again:

```csharp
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
```

[Write a rule of your own](./write-a-rule.md) has the complete code to copy: the project, the rule and its test. You need no package to use it. Reference the project from your test projects, and the next build has the rule.

## Let the tool repair it

Most people know a code fixer as the light bulb of an IDE. An agent runs the same fixer from the command line, for all findings at once:

```sh
dotnet format analyzers src/App --diagnostics DA0001 --severity warn
```

This repaired two files in 7 seconds. With `--verify-no-changes` it changes nothing, and ends with 2 while there is a finding: good for a check in CI.

For a rule without a fixer it prints this, and ends with **0**:

```text
Unable to fix DA0003. No associated code fix found.
```

So success is no proof: build again.

Not every rule should have a fixer:

| The right answer | Fixer | Example |
| --- | --- | --- |
| is always the same | yes | [`DA0006`](./rules/DA0006.md) passes `StringComparer.Ordinal` |
| is known only to a person | no, and the message says so | [`DA0002`](./rules/DA0002.md) asks for the reason |
| depends on the place | no, and the message names the choices | [`DA0003`](./rules/DA0003.md): catch less, log or rethrow |

The rule about waiting belongs in the last row. Where there is a fixer, let the message name the command, so that the agent finds it. And read the diff before you commit: the fixer of DA0001 also deletes a comment with a real reason, when the `WHY:` in front of it is missing.

## Noise is worse with an agent

A person shrugs at a false warning. We saw agents obey it and change good code. So measure a rule before you switch it on:

1. Run it over your repositories without changing them: put the `<Analyzer Include="..." />` into a file of its own and build with `-p:CustomAfterDirectoryBuildTargets=<full path of that file>`.
2. Read every finding in shipped code and mark it: a real bug, or harmless.
3. Most are real: make it an error. Few are real: leave it off.
4. Take the real cases into a narrower rule, and measure again.

In our repositories, two promising rules about culture gave 91 findings in shipped code and no real bug. Our own two are narrower: 12 of the 14 findings of DA0006 were real, and 15 of the 17 of DA0007. Google asks this of a new check: "[Produce less than 10% effective false positives](https://abseil.io/resources/swe-book/html/ch20.html)". We are not there yet.

## Our rules

[DragoAnt.Analyzers](../src/DragoAnt.Analyzers/package.readme.md) has the habits that we met more than once. Each page has bad and good code, the corner cases and the limits.

| Rule | The habit | Bad | Good | Fix |
| --- | --- | --- | --- | --- |
| [`DA0001`](./rules/DA0001.md) | a comment repeats the code | `// Take five items` | `// WHY: the order service rejects more than five.` | `dotnet format analyzers --diagnostics DA0001 --severity warn` |
| [`DA0002`](./rules/DA0002.md) | a warning is in the way, so it is switched off | `#pragma warning disable CA2000` | `#pragma warning disable CA2000 // the factory disposes it` | by hand |
| [`DA0003`](./rules/DA0003.md) | an error is in the way, so it is swallowed | `catch (Exception) { return null; }` | `catch (HttpRequestException error) { log.Write(error); return null; }` | by hand |
| [`DA0004`](./rules/DA0004.md) | a call can fail, and nobody asks | `orders.Cancel(id);` | `if (!orders.Cancel(id).Succeeded) { ... }` | by hand |
| [`DA0005`](./rules/DA0005.md) | an exception says nothing | `throw new InvalidOperationException();` | `throw new InvalidOperationException($"There is no user {id}");` | by hand |
| [`DA0006`](./rules/DA0006.md) | text is sorted, and nobody says how | `names.OrderBy(n => n)` | `names.OrderBy(n => n, StringComparer.Ordinal)` | `dotnet format analyzers --diagnostics DA0006 --severity warn` |
| [`DA0007`](./rules/DA0007.md) | a number becomes text in the language of the computer | `$"{name};{price}"` | `string.Create(CultureInfo.InvariantCulture, $"{name};{price}")` | by hand |

DA0007 is the rule for the mistake at the start: it reports `ExplicitDefaultValue.ToString()` when the text is returned or joined to other text, but not when it goes into a variable first, as in the line above.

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
