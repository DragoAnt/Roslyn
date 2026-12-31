# DragoAnt.Analyzers

Rules for .NET code that people and coding agents write together. An agent forgets a written rule, but it reads every warning of the build. So each finding says what is wrong and what to do. Where no tool can know the answer, like the reason for something, there is no automatic fix.

Why a warning works better than a line in a text file, and how to write your own rule in an evening: [The agent reads every warning](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules-for-agents.md).

## Install

```sh
dotnet add package DragoAnt.Analyzers
```

It is a development dependency: nothing of it reaches the users of your package. It needs the .NET 10 SDK or newer; an older compiler skips it with the warning `CS9057`.

## Rules

| Id | Rule | Severity | Fix |
| --- | --- | --- | --- |
| [DA0001](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0001.md) | A comment starts with `WHY:` and gives a reason, or it goes | Warning | deletes it |
| [DA0002](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0002.md) | A risky warning that is switched off in the code says why | Warning | by hand |
| [DA0003](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0003.md) | A `catch` of every error logs it, throws it on, or says why it drops it | Warning | by hand |
| [DA0004](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0004.md) | A result that can say "failed", like `IdentityResult`, is looked at | Warning | by hand |
| [DA0005](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0005.md) | An exception has a message that says what went wrong | Warning | by hand |
| [DA0006](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0006.md) | Who sorts text says how, so that the order is the same on every computer | Warning | passes `StringComparer.Ordinal` |
| [DA0007](https://github.com/DragoAnt/Roslyn/blob/main/docs/rules/DA0007.md) | A number or a date becomes text in a language somebody chose | Warning | by hand |

For DA0001 and DA0006, a person or an agent runs the fix for all findings at once with `dotnet format analyzers --diagnostics DA0006 --severity warn`; read the diff before you commit. For the other rules the same command prints `Unable to fix` and still ends with 0, so build again to see what is left.

```csharp
// Take five items                                          <- DA0001
var page = items.Take(5);

// WHY: the order service rejects more than five items.     <- fine
var page = items.Take(5);
```

The other rules are about what an agent does to get a build green, or forgets:

```csharp
#pragma warning disable CA2000
//                      ^ DA0002: why?

try { return await orders.LoadAsync(id); }
catch (Exception) { return null; }                    // <- DA0003: nobody hears of the error

await users.SetTwoFactorEnabledAsync(user, true);     // <- DA0004: did it work?

throw new InvalidOperationException();                // <- DA0005: what is invalid?

foreach (var name in names.OrderBy(n => n)) { }       // <- DA0006: another order on another computer

File.WriteAllText(path, $"width: {1.5}");             // <- DA0007: "1.5" here, "1,5" there
```

For DA0001, other prefixes that may stay, for your team or a tool, go into `.editorconfig`; `WHY:`, `TODO` and the comments of well-known tools stay anyway:

```ini
[*.cs]
DA0001.kept_prefixes = SAFETY:, NOTE(perf):, my-tool-directive
```

## Start in a repository with many comments

The first build can report hundreds. Make DA0001 a suggestion for the start, then fix one project after the other:

```sh
dotnet format analyzers src/App --diagnostics DA0001 --severity info
```

`--severity info` includes suggestions; `warn` would skip them. Read the diff before you commit: a comment with a real reason and without the prefix goes too.

The package is also a small example of an analyzer built on [DragoAnt.Roslyn.Shared.Sources](https://www.nuget.org/packages/DragoAnt.Roslyn.Shared.Sources).

Licensed under the MIT license.
