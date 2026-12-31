# DragoAnt.Roslyn.Testing

Tests for Roslyn analyzers, code fixes and source generators that need no example.

An example-based test says what a rule does with the code you thought of. This package runs the rule over a lot of real code, and over broken code, and checks what must always hold. It also checks that a generator really caches. Use it next to [Microsoft.CodeAnalysis.Testing](https://github.com/dotnet/roslyn-sdk/tree/main/src/Microsoft.CodeAnalysis.Testing), not in its place.

## Install

```sh
dotnet add package DragoAnt.Roslyn.Testing
```

It works with every test framework: a failed check throws `RoslynTestingException`. It needs .NET 10 and Roslyn 5.0, the compiler of the first .NET 10 SDK, or newer.

## Hunt with real code

Run a rule and its fix over every file of a folder:

```csharp
public class MyRuleHunt
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "../../../../../src");

    public static TheoryData<string> Files() => new(RuleHunt.Files(Folder));

    [Theory]
    [MemberData(nameof(Files))]
    public async Task The_fix_leaves_code_that_compiles(string file) =>
        await RuleHunt.RunAsync(new MyAnalyzer(), new MyFix(), File.ReadAllText(Path.Combine(Folder, file)), new RuleHuntOptions
        {
            File = file,
            NoNewErrors = true,
            NothingLeft = true,
        });
}
```

Always checked: the rule and the fix don't throw or hang, the fix is offered and changes something, a second fix changes nothing more, and LF and CRLF give the same findings. A failure shows the file, the seed and the smallest code that fails:

```text
The fix changed the code itself: 'return' is now 'return1'.

File: src/Cart.cs, seed: 0.
The smallest code that shows it. To repeat it, give this code to RuleHunt.RunAsync without Change:
    int Count()
    {
        return /* x */1;
    }
```

## Broken code

An editor runs your rule after every key, so it sees half a file all the time:

```csharp
public class MyRuleInAnEditor
{
    [Fact]
    public Task Half_a_file_does_not_break_the_rule() =>
        RuleHunt.RunBrokenAsync(new MyAnalyzer(), new MyFix(), "class Cart { int Count() { return 1; } }");
}
```

## Generators

Name the steps of the generator with `WithTrackingName`, and check that an edit that doesn't matter runs none of them again:

```csharp
public class MyGeneratorTests
{
    [Fact]
    public void It_caches()
    {
        var code = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText("class Cart { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorCheck.Run(new MyGenerator(), code, steps: ["Names"]);
    }
}
```

It also fails when a step keeps a symbol, a syntax node or a compilation, when the generator reports an error, when the generated code doesn't compile, and when a named step never ran.

## Analyzers that collect data, and MSBuild files

`AnalyzerRun` runs an analyzer over projects in memory, with build properties and additional files, and returns its diagnostics with their properties. `BuildFolder` runs a real `dotnet build` in a clean folder, for a package with `.props` or `.targets`. [Examples](https://github.com/DragoAnt/Roslyn/blob/main/docs/testing.md#analyzers-that-collect-data).

All options: [docs/testing.md](https://github.com/DragoAnt/Roslyn/blob/main/docs/testing.md).

Licensed under the MIT license.
