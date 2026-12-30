# Test analyzers, fixes and generators

[DragoAnt.Roslyn.Testing](../src/DragoAnt.Roslyn.Testing/package.readme.md) checks what must always hold, over code that nobody wrote for the test. This page has the details; the package page has a first example for each part.

## The hunt

`RuleHunt.RunAsync(analyzer, fix, source, options)` checks one source. Without a fix, pass `null`. It checks, always:

- the rule and the fix don't throw (what a build shows as `AD0001`) and don't hang;
- the findings are the same with LF and with CRLF;
- the fix is for a diagnostic of the rule, and a fix that is offered changes something. A change only in another file, in the file name or in the project options counts (`WellKnownFixAllProviders.BatchFixer` drops such a change, so it needs an own fix-all provider or none), and the finding may stay;
- the fix is offered for at least one finding of each id it names, when there are findings of that id;
- the fix, run a second time, changes nothing more. Every fix the light bulb offers runs, each one for all findings of the file: with its fix-all provider, or finding by finding when it has none. At most 20 different fixes (equivalence keys) run per file, the first ones in it.

You choose the rest in `RuleHuntOptions`:

| Option | What it does |
| --- | --- |
| `File` | the name in a failure message; the random numbers start from it, so the same file gives the same run |
| `Seed` | another number gives the same file other random places |
| `Change` | changes the source before the run |
| `References` | what the source is compiled against; without it, the assemblies of the running test |
| `SameTokens` | the fix changes no token and no directive, and moves no code across a directive: for rules about comments and layout. Line ends inside a string count as a change |
| `NoNewErrors` | the fix brings no compiler error. Errors that were there before are fine, so a file runs without its project. Counted by id, because a fix may rename what an error names: one that goes hides a new one with the same id |
| `NothingLeft` | after the fix the rule reports nothing. A finding for which only another fix is offered may stay until that one runs |
| `AllowFindingsWithoutFix` | the fix may be offered for no finding at all: for a fix that is offered only sometimes |
| `Check` | an own check of the code before and after the fix; throw to fail |
| `Timeout` | when a pass counts as hanging; one minute without it |

`RunAsync` returns the number of findings. Look at it once: a hunt that finds nothing tests nothing.

## Put something in the way

`RuleHunt.Salt` puts pieces of text between tokens, at up to 20 random places per file. A piece that would change the tokens or the directives of the code is left out, so `#if` or `#pragma` as a piece does nothing; put those in with an own `Change`. An empty list of pieces throws an `ArgumentException`. Comments in unusual places break many fixes:

```csharp
public class CommentsEverywhere
{
    private static readonly string[] Comments = ["/* x */", " // x\n", "\n// x\n"];

    [Fact]
    public Task The_fix_keeps_comments() =>
        RuleHunt.RunAsync(new MyAnalyzer(), new MyFix(), "class Cart { int Count() { return 1; } }", new RuleHuntOptions
        {
            Change = (source, random) => RuleHunt.Salt(source, random, Comments),
            Check = (before, after) => Assert.Equal(before.Split('x').Length, after.Split('x').Length),
        });
}
```

## After a failure

The message has the smallest code that still fails in the same way, once as code and, when it is short, once as a C# string. Give it to `RuleHunt.RunAsync` with the same options and without `Change`, and it fails again. Keep it as a test. The search for it ends after five seconds, so a very large file can stay larger than needed.

## Broken code

`RuleHunt.RunBrokenAsync` damages the source in three ways, cut in the middle, three tokens dropped, three tokens doubled, and runs the rule and its fix over each. A file without tokens, such as one with only comments, is only cut. They must not throw or hang; the other checks are for whole code. `Change`, `References`, `File`, `Seed` and `Timeout` work as above.

## Generators

`GeneratorCheck.Run(generator, compilation, steps, options)` runs the generator, edits the code, and runs it again. It checks:

- each step in `steps` ran. A wrong name, or code that gives the step nothing to do, fails: nothing would have been checked;
- each output of these steps comes from the cache in the second run;
- the output of the generator comes from the cache too, unless you give an own `Edit`, which may matter to steps you did not name;
- no output of these steps holds a `Compilation`, `ISymbol`, `SyntaxNode`, `SyntaxTree`, `SemanticModel` or `IOperation`, however deep. A `Location` holds a syntax tree;
- the generator reports no error diagnostic;
- the code compiles together with the generated code.

The edit is a comment at the end of every file. It makes every syntax tree new and moves nothing, so a step that keeps a node is caught and one that keeps values is not. Give an own `Edit` when your generator reads the text of a whole file, or for a stronger check:

```csharp
public class StrongerEdit
{
    [Fact]
    public void A_new_field_does_not_matter()
    {
        var code = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText("class Cart { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorCheck.Run(
            new MyGenerator(),
            code,
            steps: ["Names"],
            new GeneratorCheckOptions
            {
                Edit = all => all.ReplaceSyntaxTree(all.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText("class Cart { int Count; }")),
            });
    }
}
```

`GeneratorCheckOptions` has:

| Option | What it does |
| --- | --- |
| `Edit` | an own edit that must not matter to the steps |
| `Configure` | gets the driver before the first run: add additional files with `AddAdditionalTexts` and options with `WithUpdatedAnalyzerConfigOptions` |
| `AllowErrorDiagnostics` | the generator may report an error, for a test of that error; the code must still compile |

The return value is the result of the second run, for a look at the generated sources.

## Analyzers that collect data

`AnalyzerRun` runs an analyzer with what a build gives it: MSBuild properties, additional files, and the finished assemblies of other projects. It is for an analyzer that [writes down what it sees](./collecting.md), where the test looks at the properties of a diagnostic and not at its place:

```csharp
public class MyAnalyzerCollects
{
    private static readonly TestProject Goods = new("Northwind.Goods")
    {
        Files = { ["Goods.cs"] = "public class Goods { public void Pack() { } }" },
    };

    [Fact]
    public async Task It_writes_down_the_call()
    {
        var shop = new TestProject("Northwind.Shop")
        {
            Files = { ["/repo/src/Shop.cs"] = "class Shop { void Sell(Goods goods) => goods.Pack(); }" },
            Projects = { Goods },
        };
        var run = new AnalyzerRun(new MyAnalyzer())
        {
            BuildProperties = { ["PackageId"] = "Northwind.Shop" },
            AdditionalFiles = { ["analyzer-packages.tsv"] = "Northwind.Goods\tNorthwind.Goods\t1.2.0" },
        };

        var found = await run.RunAsync(shop);

        Assert.Equal("1.2.0", Assert.Single(found).Properties["version"]);
    }
}
```

- A project is compiled once, so keep one that many tests use in a static field. Code that doesn't compile fails the test, and so does an exception of the analyzer.
- `EditorConfig` holds the settings of an `.editorconfig` for every file. `TestProject.Options` are the options of the compiler, such as warnings as errors, and `TestProject.References` the other assemblies; without it, those of the running test.

## Packages with MSBuild files

A `.props` or `.targets` file is tested only by a real build. `BuildFolder` makes a folder for it that gets nothing from the folders above, runs `dotnet` there without the state of the running test, and deletes the folder at the end:

```csharp
public class MyTargets
{
    [Fact]
    public async Task The_build_writes_the_file()
    {
        using var folder = new BuildFolder();
        folder.Write("Directory.Build.targets", $"""<Project><Import Project="{Path.GetFullPath("My.targets")}" /></Project>""");
        folder.Write("Shop.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>""");
        folder.Write("Shop.cs", "class Shop;");

        await folder.DotNetAsync(["build", "-p:Collect=true"]);

        Assert.NotNull(folder.Read("obj/calls.json"));
    }
}
```

`DotNetAsync` returns the output, and throws with the output when the exit code is not zero. A command that runs longer than `Timeout`, five minutes without it, is stopped.
