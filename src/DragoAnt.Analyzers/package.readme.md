# DragoAnt.Analyzers

Rules for .NET code that people and coding agents write together. An agent forgets a written rule, but it reads every warning of the build. So each finding says what is wrong and what to do. Where no tool can know the answer, like the reason for something, there is no automatic fix.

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

```csharp
// Take five items                                          <- DA0001
var page = items.Take(5);

// WHY: the order service rejects more than five items.     <- fine
var page = items.Take(5);
```

Other prefixes that may stay, for your team or a tool, go into `.editorconfig`; `WHY:`, `TODO` and the comments of well-known tools stay anyway:

```ini
[*.cs]
DA0001.kept_prefixes = SAFETY:, NOTE(perf):, my-tool-directive
```

## Start in a repository with many comments

The first build can report hundreds. Make the rule a suggestion for the start, then fix one project after the other:

```sh
dotnet format analyzers src/App --diagnostics DA0001 --severity info
```

`--severity info` includes suggestions; `warn` would skip them. Read the diff before you commit: a comment with a real reason and without the prefix goes too.

The package is also a small example of an analyzer built on [DragoAnt.Roslyn.Shared.Sources](https://www.nuget.org/packages/DragoAnt.Roslyn.Shared.Sources).

Licensed under the MIT license.
