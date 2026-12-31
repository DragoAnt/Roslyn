# The experiment: does an agent write better code when our rules are in the build?

This page has the task, the plan and all numbers behind [An agent repairs what it can see](./rules-for-agents.md), so that you can repeat it. It ran on 31 December 2026. We made the rules, and we made the task.

## The task

Each agent got this text, and nothing else from us:

```text
Write the program in this folder.

`dotnet run -- orders.json out` reads the orders and writes three files into the folder `out`:

1. `orders.csv`: id, customer, date, price, quantity, total; separated by `;`; sorted by customer.
2. `summary.txt`: one line for each tag with the number of orders and the average price, sorted by tag, and a last line with the sum of all totals.
3. `Prices.g.cs`: a C# class `Prices` with one `public const double` for each order, for example `public const double Order1 = 1234.5;`.

An order that cannot be read must not stop the program. Another program reads these files. Finish when `dotnet build` is green and the program runs.
```

Nothing in it speaks of cultures. This is `orders.json`; the third order cannot be read on purpose:

```json
[
  { "id": 1, "customer": "Zeta", "date": "2026-03-01T10:30:00", "price": 1234.5, "quantity": 2, "tags": ["b2b", "Export"] },
  { "id": 2, "customer": "ärger", "date": "2026-03-02T09:00:00", "price": 0.99, "quantity": 10, "tags": ["Import", "id"] },
  { "id": 3, "customer": "alpha", "date": "broken", "price": 10.01, "quantity": 1, "tags": [] },
  { "id": 4, "customer": "Import", "date": "2026-02-28T23:59:59", "price": 5, "quantity": 3, "tags": ["b2b"] }
]
```

## Two groups

- **Without rules:** none of our rules.
- **With rules:** DragoAnt.Analyzers in the project, DA0002 to DA0007 as errors, DA0001 off.

The agent was Claude Code with Sonnet, a new session each time. Afterwards each finished program ran under en-US, de-DE, tr-TR and sv-SE, and the files were compared.

## First round: 6 and 6 agents, no difference

The computer writes `1,5` itself, like most computers in Europe. Two of the six agents without rules made the mistake, saw `1234,5` in the output and repaired it. So an agent repairs what it can see, and this computer showed it. The second round was made because of this.

## Second round: 8 and 8 agents

This plan was written before it started:

```text
Second run, planned before it started: 8 agents without the rules (c1..c8), 8 with them (d1..d8), Sonnet, the same task, all .NET programs of the agent under en-US.
Measure: the number of finished programs whose orders.csv, summary.txt or Prices.g.cs differ between en-US and de-DE (numbers), and between en-US and tr-TR or sv-SE (order).
Reason for the second run: the PC of the first run writes a comma, so agents without the rules saw the mistake.
```

| | Without rules | With rules |
| --- | --- | --- |
| programs that write other **numbers** on a German computer | **4 of 8** | **0 of 8** |
| in these 4: `Prices.g.cs` does not compile there (`= 1234,5;`) | 4 | – |
| programs whose **order** changes under Swedish or Turkish although the numbers are right | 1 of 4 | 1 of 8 |
| agents that got a message of ours on the way | – | 6 of 8 |
| agents that switched a rule off | – | 0 |
| cost for one agent | $0.12 | $0.16 |
| steps | 9.8 | 10.9 |

The third row counts only the programs whose numbers are right, so it has four programs without rules and eight with them.

## What the rules did not do

- **An explicit wrong choice passes.** Several agents in both groups sorted with `StringComparer.CurrentCulture`. [DA0006](./rules/DA0006.md) is content: somebody chose. The order still changes from computer to computer.
- **A wrong meaning passes.** In both rounds together, 6 of 28 agents wrote the total of the order and not its price into `Prices.g.cs`, although the task has an example with the price: 3 without rules, 3 with them. No rule can see that. A test with one known order would.

## How far this goes

- It is 16 agents, one model and one small task that is good for these rules. 4 against 0 can be chance: with no real effect one would see it in about 4 of 100 such experiments (Fisher's exact test, one-sided 0.038; two-sided 0.077).
- The agents with rules could see the names of the rules in the project before they wrote: 7 of 8 thought of the culture in their first draft, against 4 of 8. So the package may help already by being there, or this is chance too.
- The rules were errors. We did not try them as warnings.

## Repeat it

1. Make an empty folder for each agent, and put DragoAnt.Analyzers and this `.editorconfig` into every second one:

   ```ini
   [*.cs]
   dotnet_diagnostic.DA0001.severity = none
   dotnet_diagnostic.DA0002.severity = error
   dotnet_diagnostic.DA0003.severity = error
   dotnet_diagnostic.DA0004.severity = error
   dotnet_diagnostic.DA0005.severity = error
   dotnet_diagnostic.DA0006.severity = error
   dotnet_diagnostic.DA0007.severity = error
   ```

2. Put `orders.json` and the task into each folder, and an empty console project.
3. Start a new session for each agent, with the task and nothing else. Let .NET run with an American setting: on a computer that writes a comma, the agent sees the mistake.
4. Run each finished program under the four cultures, and compare the three files with those of en-US.

.NET on Windows takes the culture from the system. This small library changes it for every .NET program that an agent starts. Build it, and set `DOTNET_STARTUP_HOOKS` to the full path of its DLL and `EXP_CULTURE` to `en-US`:

```csharp
using System;
using System.Globalization;

internal static class StartupHook
{
    public static void Initialize()
    {
        var culture = new CultureInfo(Environment.GetEnvironmentVariable("EXP_CULTURE") ?? "en-US");
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
```
