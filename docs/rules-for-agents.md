# An agent repairs what it can see

We gave twelve coding agents one small task: read four orders, and write a CSV file, a summary and a C# file with the prices. Six had our rules in the build, six had none. There was no difference.

Then we saw why. Our computer writes `1,5` itself, like most computers in Europe. Two of the six agents without rules wrote numbers the way the computer does, saw `1234,5` in their own output, and repaired it. An agent repairs what it can see.

So we planned a second round, with .NET in an American setting, where this mistake looks right.

## Sixteen agents, one task

Eight agents had no rules. Eight had our rules DA0002 to DA0007 as errors. Each was a new session of Claude Code with Sonnet, and nothing in the task speaks of cultures. Then every finished program ran with an American, German, Turkish and Swedish setting:

| | Without rules | With rules |
| --- | --- | --- |
| programs that write other numbers on a German computer | **4 of 8** | **0 of 8** |
| programs with the right numbers, but another order in Swedish or Turkish | 1 of 4 | 1 of 8 |
| agents that got a message of a rule | – | 6 of 8 |
| agents that switched a rule off | – | 0 of 8 |
| cost of one agent | $0.12 | $0.16 |

In each of these four, the C# file does not compile in Germany: `= 1234,5;`.

Four against none can be chance: if the rules did nothing, about 4 of 100 such experiments would still end like this, or 8 counting both directions. It was one model and one small task, and we made both the rules and the task. The agents with rules could read the names of the rules in the project, and seven of eight thought of the culture in their first draft, against four of eight. So the package may help by being there, or that is chance too. Repeat it: [the task, the plan and all numbers](./rules-for-agents-experiment.md).

One exchange, from the first round. The agent wrote:

```csharp
csvLines.Add($"{o.Id};{o.Customer};{o.Date:yyyy-MM-ddTHH:mm:ss};{o.Price};{o.Quantity};{o.Total}");
```

The build said, without the path and the link (today it says "culture", not "language"):

```text
error DA0007: The text of 'o.Price' depends on the language of the computer: 1.5 is '1,5' on a German one. Fix: format it with CultureInfo.InvariantCulture, or with CultureInfo.CurrentCulture if a person reads it.
```

The agent said: "The analyzer requires explicit culture. I'll use `CultureInfo.InvariantCulture` for the machine-readable files (CSV, C#) and format accordingly". It corrected this line and three other places.

What the rules did not do:

- **A wrong choice passes.** Several agents in both groups sorted with `StringComparer.CurrentCulture`. DA0006 only asks that somebody chooses, and the order still changes with the computer.
- **A wrong meaning passes.** In both rounds together, 6 of 28 agents wrote the total of the order into the C# file, and not its price. Three of them had the rules. A test with one known order would find it.

## What an agent gets wrong

None of these mistakes is new, and people make all of them. New is how fast the code arrives. The compiler catches a method that the agent invents. Two kinds are left for a lint.

**The code compiles and is wrong.** The build is green, and so is every test on your computer:

```csharp
var line = $"{name};{price}"; // 10.01 here, 10,01 on a German server
```

CA1305, the .NET rule for this, does not see the line. Meziantou's MA0076 does, and every whole number with it.

**The agent hides the problem.** Something was in the way of a green build, and now nobody sees it:

```csharp
try { Save(order); } catch { } // the order is gone, and nobody knows
```

## Why the build, and not a text file

You can write "never swallow an exception" into `AGENTS.md`, and then you have to read the code to know whether it helped. The build names the line and says what to do. Anthropic says about [such checks](https://code.claude.com/docs/en/best-practices): "If you give it something that comes back pass or fail, Claude can close that loop itself."

A warning is not yet pass or fail. `dotnet build` succeeds with a hundred of them, and the next build, with nothing changed, does not even show them. So make the rule an error, as we did:

```ini
[*.cs]
dotnet_diagnostic.DA0007.severity = error
```

For all warnings at once, build with `-warnaserror --no-incremental`. Without the second switch, a project that is already built passes.

## The message is a prompt

This one is true, and it helps nobody:

```text
Avoid Task.Delay in tests.
```

An agent can satisfy it by removing the call, or with `Thread.Sleep`. This one says what is wrong here, what to do, and which easy fix is wrong:

```text
This test waits 500 ms and hopes that the work is done by then. Fix: await the work itself, or ask for the result in a loop with a timeout. A larger number is not a fix.
```

OpenAI writes its messages [this way](https://openai.com/index/harness-engineering/): "Because the lints are custom, we write the error messages to inject remediation instructions into agent context."

## Write your own in an evening

A test fails now and then, somebody adds `await Task.Delay(500)`, and it is green until the build server is busy. The core of a rule against that: is this number the length of a wait? Inside a loop it is fine, because the loop checks and waits again:

```csharp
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
```

[Write a rule of your own](./write-a-rule.md) has everything to copy: the project, the rule, its test, and what it misses.

## Let the tool repair it

An agent runs a code fix from the command line, for all findings at once:

```sh
dotnet format analyzers src/App --diagnostics DA0006 --severity warn
```

Use a relative path. On Windows, a full path with `/` finds nothing and exits with code 0.

With `--verify-no-changes` it changes nothing, and exits with code 2 as long as a finding is left. For a rule without a code fix it prints this, and exits with code 0:

```text
Unable to fix DA0003. No associated code fix found.
```

So exit code 0 proves nothing: build again.

| The right answer | Code fix | Example |
| --- | --- | --- |
| is nearly always the same | yes | [`DA0006`](./rules/DA0006.md) passes `StringComparer.Ordinal` |
| is one of two, and the tool knows only one | yes, but read the diff | [`DA0001`](./rules/DA0001.md) deletes a comment without `WHY:`, also one with a real reason |
| is known only to a person | no | [`DA0002`](./rules/DA0002.md) asks for the reason |
| depends on the place | no | [`DA0003`](./rules/DA0003.md) names the choices: catch less, log or rethrow |

If a rule has a code fix, let its message name the command.

## Noise is worse with an agent

A person ignores a false warning. An agent has no reason to: the message says fix, so it fixes. So measure a rule before you switch it on:

1. Run it over your repositories without changing them. Write this file, and build with `-p:CustomAfterDirectoryBuildTargets=<full path of the file>`:

   ```xml
   <Project>
     <ItemGroup>
       <Analyzer Include="C:/rules/Team.Analyzers.dll" />
     </ItemGroup>
   </Project>
   ```

2. Read every finding in shipped code and mark it: a real bug, or harmless.
3. Most are real, or there are few and each is cheap to fix: make it an error. Many findings and few real: leave it off.
4. Take the real cases into a narrower rule, and measure again.

We ran thirteen existing rules about code that depends on the computer over our twelve repositories: 416 findings in shipped code, 23 of them real. MA0076 alone gave 90, none of them real. From the bugs we made two narrower rules, DA0006 and DA0007. In eleven of the repositories they report 31 places, 27 of them real. They were made for this code, so that is a best case, and "real" is our reading, not a run.

[DragoAnt.Analyzers](../src/DragoAnt.Analyzers/package.readme.md) has a rule for each habit that we saw more than once, each with a page of examples and limits.

## What a rule cannot do

A rule knows only the mistakes that somebody thought of. One of our source generators copied the default value of a parameter into C# code. Reduced to one line:

```csharp
var literal = parameter.ExplicitDefaultValue.ToString();
```

On a German computer, `double ratio = 10.01` came out as `10,01`. In that repository CA1305 was an error. It said nothing, and by its own definition it was right: `ExplicitDefaultValue` is an `object`, whose `ToString` takes no culture. DA0007, which we later wrote for this kind of mistake, would have missed this line too: it reports `ToString()` of an `object` only when the text is returned or joined at once, and ours went into a variable first.

The culture was only one of the bugs there. For C# code Roslyn has `SymbolDisplay`: the generator now uses it for strings, and writes numbers with the invariant culture and a suffix.

A rule sees that a reason is there, not that it is true. It cannot say whether the feature is the one you asked for: that takes a test, and somebody who knows what was asked. And it cannot decide for you. When a finding needs a decision, the message should say so, and the agent should ask.

## Read more

- [Using Linters to Direct Agents](https://factory.com/news/using-linters-to-direct-agents), Alvin Sng, Factory: architecture and boundaries as lint rules.
- [Lint and Types as Guardrails](https://stevekinney.com/courses/self-testing-ai-agents/lint-and-types-as-guardrails), Steve Kinney: messages that are written like prompts.
- [Static Analysis](https://abseil.io/resources/swe-book/html/ch20.html), Caitlin Sadowski, Software Engineering at Google: how many false alarms people accept.
- [Write your first analyzer and code fix](https://learn.microsoft.com/dotnet/csharp/roslyn-sdk/tutorials/how-to-write-csharp-analyzer-code-fix), Microsoft: the same evening in small steps, with a code fix.