using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class SortedTextTests
{
    [Theory]
    [InlineData("names.{|DA0006:OrderBy(n => n)|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, null)|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, default(IComparer<string>))|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderByDescending(n => n)|};", "names.OrderByDescending(n => n, StringComparer.Ordinal);")]
    [InlineData("items.OrderBy(i => i.Id).{|DA0006:ThenBy(i => i.Name)|};", "items.OrderBy(i => i.Id).ThenBy(i => i.Name, StringComparer.Ordinal);")]
    [InlineData("items.OrderBy(i => i.Id).{|DA0006:ThenByDescending(i => i.Name)|};", "items.OrderBy(i => i.Id).ThenByDescending(i => i.Name, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:Order()|};", "names.Order(StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderDescending()|};", "names.OrderDescending(StringComparer.Ordinal);")]
    [InlineData("names.AsParallel().{|DA0006:OrderBy(n => n)|};", "names.AsParallel().OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("Enumerable.{|DA0006:OrderBy(names, n => n)|};", "Enumerable.OrderBy(names, n => n, StringComparer.Ordinal);")]
    [InlineData("list.{|DA0006:Sort()|};", "list.Sort(StringComparer.Ordinal);")]
    [InlineData("list.{|DA0006:Sort(0, 5, null)|};", "list.Sort(0, 5, StringComparer.Ordinal);")]
    [InlineData("maybe?.{|DA0006:Sort()|};", "maybe?.Sort(StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array)|};", "Array.Sort(array, StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array, 0, 5)|};", "Array.Sort(array, 0, 5, StringComparer.Ordinal);")]
    [InlineData("Array.{|DA0006:Sort(array, numbers)|};", "Array.Sort(array, numbers, StringComparer.Ordinal);")]
    [InlineData("array.AsSpan().{|DA0006:Sort()|};", "array.AsSpan().Sort(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>()|};", "_ = new SortedSet<string>(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>(names)|};", "_ = new SortedSet<string>(names, StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>|} { \"b\" };", "_ = new SortedSet<string>(StringComparer.Ordinal) { \"b\" };")]
    [InlineData("SortedSet<string> set = {|DA0006:new()|};", "SortedSet<string> set = new(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedDictionary<string, int>()|};", "_ = new SortedDictionary<string, int>(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedList<string, int>(5)|};", "_ = new SortedList<string, int>(5, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:ToImmutableSortedSet()|};", "names.ToImmutableSortedSet(StringComparer.Ordinal);")]
    [InlineData("items.{|DA0006:ToImmutableSortedDictionary(i => i.Name, i => i.Id)|};", "items.ToImmutableSortedDictionary(i => i.Name, i => i.Id, StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:Create<string>()|};", "ImmutableSortedSet.Create<string>(StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:Create(\"b\", \"a\")|};", "ImmutableSortedSet.Create(StringComparer.Ordinal, \"b\", \"a\");")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateRange(names)|};", "ImmutableSortedSet.CreateRange(StringComparer.Ordinal, names);")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateBuilder<string>()|};", "ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedDictionary.{|DA0006:Create<string, int>()|};", "ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);")]
    [InlineData("ImmutableArray.Create(\"b\").{|DA0006:Sort()|};", "ImmutableArray.Create(\"b\").Sort(StringComparer.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", \"b\")|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(null, \"b\")|};", "_ = string.Compare(null, \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = \"a\".{|DA0006:CompareTo(\"b\")|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("list.Sort((a, b) => a.{|DA0006:CompareTo(b)|});", "list.Sort((a, b) => string.Compare(a, b, StringComparison.Ordinal));")]
    [InlineData("Enumerable.{|DA0006:OrderBy(keySelector: n => n, source: names)|};", "Enumerable.OrderBy(keySelector: n => n, source: names, comparer: StringComparer.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(strB: \"a\", strA: \"b\")|};", "_ = string.Compare(strB: \"a\", strA: \"b\", comparisonType: StringComparison.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, null!)|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(n => n, (null))|};", "names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.{|DA0006:OrderBy(comparer: null, keySelector: n => n)|};", "names.OrderBy(comparer: StringComparer.Ordinal, keySelector: n => n);")]
    [InlineData("list.{|DA0006:Sort((IComparer<string>?)null)|};", "list.Sort(StringComparer.Ordinal);")]
    [InlineData("list.{|DA0006:Sort(comparer: (null))|};", "list.Sort(comparer: StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateBuilder<string>(null!)|};", "ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:CreateRange(items: names)|};", "ImmutableSortedSet.CreateRange(StringComparer.Ordinal, items: names);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>((IComparer<string>?)null)|};", "_ = new SortedSet<string>(StringComparer.Ordinal);")]
    [InlineData("_ = {|DA0006:new SortedSet<string>(names, null)|};", "_ = new SortedSet<string>(names, StringComparer.Ordinal);")]
    [InlineData("items.{|DA0006:ToImmutableSortedDictionary(i => i.Name, i => i.Id, null, null)|};", "items.ToImmutableSortedDictionary(i => i.Name, i => i.Id, StringComparer.Ordinal, null);")]
    [InlineData("items.{|DA0006:ToImmutableSortedDictionary(elementSelector: i => i.Id, keySelector: i => i.Name)|};", "items.ToImmutableSortedDictionary(elementSelector: i => i.Id, keySelector: i => i.Name, keyComparer: StringComparer.Ordinal);")]
    [InlineData("_ = \"a\".{|DA0006:CompareTo( /* the newer one */ \"b\")|};", "_ = string.Compare(\"a\", /* the newer one */ \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = \"a\" /* the older one */ .{|DA0006:CompareTo(\"b\" /* last */)|};", "_ = string.Compare(\"a\" /* the older one */ , \"b\", StringComparison.Ordinal /* last */);")]
    [InlineData("_ = \"a\" // the older one\n    .{|DA0006:CompareTo(\n        // why b\n        \"b\")|};", "_ = string.Compare(\"a\" // the older one\n    ,\n        // why b\n        \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = \"a\"\n    .{|DA0006:CompareTo(\"b\")|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("ImmutableSortedSet.{|DA0006:Create( // both\n    \"b\", \"a\")|};", "ImmutableSortedSet.Create(StringComparer.Ordinal, // both\n    \"b\", \"a\");")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", \"b\".Substring(string.{|DA0006:Compare(\"b\", \"a\")|}))|};", "_ = string.Compare(\"a\", \"b\".Substring(string.Compare(\"b\", \"a\", StringComparison.Ordinal)), StringComparison.Ordinal);")]
    [InlineData("_ = \"a\".{|DA0006:CompareTo(\"b\")|}.ToString().{|DA0006:CompareTo(\"c\")|};", "_ = string.Compare(string.Compare(\"a\", \"b\", StringComparison.Ordinal).ToString(), \"c\", StringComparison.Ordinal);")]
    [InlineData("items.{|DA0006:OrderBy(i => i.Tags.{|DA0006:OrderBy(t => t)|}.First())|}.{|DA0006:ThenBy(i => i.Name)|};", "items.OrderBy(i => i.Tags.OrderBy(t => t, StringComparer.Ordinal).First(), StringComparer.Ordinal).ThenBy(i => i.Name, StringComparer.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", \"b\", false)|};", "_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", \"b\", ignoreCase: true)|};", "_ = string.Compare(\"a\", \"b\", comparisonType: StringComparison.OrdinalIgnoreCase);")]
    [InlineData("_ = string.{|DA0006:Compare(\"a\", 0, \"b\", 0, 5)|};", "_ = string.Compare(\"a\", 0, \"b\", 0, 5, StringComparison.Ordinal);")]
    [InlineData("list.Sort(string.{|DA0006:Compare|});", "list.Sort(string.CompareOrdinal);")]
    [InlineData("Array.Sort(array, String.{|DA0006:Compare|});", "Array.Sort(array, String.CompareOrdinal);")]
    [InlineData(
        "names\n            .Where(n => n.Length > 5)\n            .{|DA0006:OrderBy(\n                n => n\n            )|}\n            .ToList();",
        "names\n            .Where(n => n.Length > 5)\n            .OrderBy(\n                n => n, StringComparer.Ordinal\n            )\n            .ToList();")]
    public Task Text_sorted_without_a_comparer_gets_the_ordinal_one(string statement, string expected) => Fixes(InMethod(statement), InMethod(expected));

    [Theory]
    [InlineData("items.{|DA0006:OrderBy(i => (i.Id, i.Name))|};")]
    [InlineData("_ = {|DA0006:new SortedDictionary<(string From, string To), int>()|};")]
    [InlineData("_ = from item in items orderby {|DA0006:item.Name|} select item;")]
    [InlineData("SortedSet<string> set = {|DA0006:[\"b\", \"a\"]|};")]
    [InlineData("ImmutableSortedSet<string> set = {|DA0006:[\"b\", \"a\"]|};")]
    [InlineData("string? a = null; _ = a?.{|DA0006:CompareTo(\"b\")|};")]
    [InlineData("Item? item = null; _ = item?.Name.{|DA0006:CompareTo(\"b\")|};")]
    [InlineData("Item? item = null; _ = item?.Name.Trim()!.{|DA0006:CompareTo(\"b\")|};")]
    [InlineData("Item? item = null; _ = item?.Tags[0].{|DA0006:CompareTo(\"b\")|};")]
    [InlineData("_ = \"a\". /* why */ {|DA0006:CompareTo(\"b\")|};")]
    [InlineData("MemoryExtensions.{|DA0006:Sort<string>(array.AsSpan())|};")]
    [InlineData("bool ignore = array.Length > 5; _ = string.{|DA0006:Compare(\"a\", \"b\", ignore)|};")]
    [InlineData("Func<string?, int> compare = \"a\".{|DA0006:CompareTo|};")]
    [InlineData("items.{|DA0006:OrderBy(i => (i.Id, (i.Name, i.Sign)))|};")]
    [InlineData("items.{|DA0006:OrderBy(i => ((int, string)?)(i.Id, i.Name))|};")]
    [InlineData("items.{|DA0006:OrderBy(i => Tuple.Create(i.Id, i.Name))|};")]
    [InlineData("names.{|DA0006:OrderBy(\n#if DEBUG\n    n => n\n#else\n    n => n + \"b\"\n#endif\n    )|};")]
    public Task Where_a_comparer_has_no_place_there_is_a_finding_and_no_fix(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("names.OrderBy(n => n, StringComparer.Ordinal);")]
    [InlineData("names.OrderBy(n => n, StringComparer.CurrentCulture);")]
    [InlineData("names.OrderBy(n => n.Length);")]
    [InlineData("items.OrderBy(i => i.Id).ThenBy(i => i.Sign);")]
    [InlineData("items.OrderBy(i => (i.Id, i.Sign));")]
    [InlineData("numbers.Order();")]
    [InlineData("list.Sort((a, b) => string.CompareOrdinal(a, b));")]
    [InlineData("list.Sort(StringComparer.Ordinal);")]
    [InlineData("Array.Sort(numbers);")]
    [InlineData("Array.Sort(numbers, array);")]
    [InlineData("_ = new SortedSet<string>(StringComparer.Ordinal);")]
    [InlineData("_ = new SortedSet<int>();")]
    [InlineData("_ = new SortedDictionary<int, string>();")]
    [InlineData("_ = new HashSet<string>();")]
    [InlineData("SortedSet<int> set = [5];")]
    [InlineData("List<string> all = [\"b\", \"a\"];")]
    [InlineData("numbers.ToImmutableSortedSet();")]
    [InlineData("ImmutableArray.Create(\"b\", \"a\");")]
    [InlineData("_ = string.Compare(\"a\", \"b\", StringComparison.Ordinal);")]
    [InlineData("_ = 5.CompareTo(6);")]
    [InlineData("names.AsQueryable().OrderBy(n => n);")]
    [InlineData("_ = from item in items.AsQueryable() orderby item.Name select item;")]
    [InlineData("items.AsQueryable().Select(i => i.Tags.OrderBy(t => t).First());")]
    [InlineData("Own.OrderBy(\"b\");")]
    [InlineData("items.OrderBy(i => ((int, char)?)(i.Id, i.Sign));")]
    [InlineData("list.Sort(string.CompareOrdinal);")]
    [InlineData("_ = nameof(string.Compare);")]
    [InlineData("_ = string.Compare(\"a\", \"b\", false, System.Globalization.CultureInfo.InvariantCulture);")]
    [InlineData("var builder = ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal); _ = builder.ToImmutableSortedSet();")]
    [InlineData("var builder = ImmutableSortedDictionary.CreateBuilder<string, int>(StringComparer.Ordinal); _ = builder.ToImmutableSortedDictionary();")]
    public Task A_comparer_a_number_or_a_query_is_fine(string statement) => Verify(InMethod(statement));

    [Fact]
    public Task The_template_of_a_generator_is_looked_at_too() => Verify("// <auto-generated/>\n#nullable enable\n" + InMethod("names.{|DA0006:OrderBy(n => n)|};"), fix: false);

    [Theory]
    [InlineData("C:/repo/src/obj/Debug/net10.0/Gen/Gen.Names/Names.g.cs", 0)]
    [InlineData("Gen/Gen.Names/Names.g.cs", 0)]
    [InlineData("C:/repo/src/Template.g.cs", 1)]
    [InlineData("C:/repo/src/Generated/Gen/Gen.Names/Names.g.cs", 0, "Generated")]
    [InlineData("C:/repo/src/Generated/Gen/Gen.Names/Names.g.cs", 0, "Generated/")]
    [InlineData("C:\\repo\\src\\Generated\\Gen\\Gen.Names\\Names.g.cs", 0, "C:\\repo\\src\\Generated")]
    [InlineData("C:/repo/Generated/Gen/Gen.Names/Names.g.cs", 0, "../Generated")]
    [InlineData("C:/repo/src/Generated/Gen/Gen.Names/Names.g.cs", 1, "")]
    [InlineData("C:/repo/src/GeneratedByHand/Names.g.cs", 1, "Generated")]
    public async Task What_a_source_generator_wrote_is_left_alone(string path, int findings, string? output = null)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The paths are those of Windows.");
        const string Source = "// <auto-generated/>\nusing System.Linq; class C { object M(string[] names) => names.OrderBy(n => n); }";
        (string, string)[] properties = output is null ? [] : [("ProjectDir", "C:\\repo\\src\\"), ("CompilerGeneratedFilesOutputPath", output)];
        Assert.Equal(findings, (await RuleTest<SortedTextAnalyzer>.FindAsync(path, Source, properties)).Length);
    }

    [Theory]
    [InlineData("Names_razor.g.cs", "Names.razor", 1)]
    [InlineData("Names_razor.decl.g.cs", "Names.razor", 1)]
    [InlineData("Index_cshtml.g.cs", "Index.cshtml", 1)]
    [InlineData("Names_razor.g.cs", "Names.tt", 0)]
    public async Task Code_a_person_wrote_in_a_Razor_file_is_looked_at_there(string generated, string file, int findings)
    {
        var source = $$"""
            // <auto-generated/>
            using System.Linq;
            class C
            {
                object Own(string[] names) => names.OrderBy(n => n);
            #line (5,15)-(5,40) 30 "C:/repo/{{file}}"
                object M(string[] names) => names.OrderBy(n => n);
            #line default
            #line hidden
                object Own2(string[] names) => names.OrderBy(n => n);
            }
            """;
        var found = await RuleTest<SortedTextAnalyzer>.FindAsync("Microsoft.CodeAnalysis.Razor.Compiler/Razor/" + generated, source);
        Assert.Equal(findings, found.Length);
        Assert.All(found, finding =>
        {
            var place = finding.Location.GetMappedLineSpan();
            Assert.Equal(("C:/repo/" + file, 4), (place.Path, place.StartLinePosition.Line));
            Assert.Empty(finding.Properties);
        });
    }

    [Fact]
    public async Task A_place_without_a_fix_does_not_stop_the_others_in_the_solution()
    {
        const string Bad = "record Bad(string Name) { static int? M(Bad? bad) => bad?.Name.CompareTo(\"b\"); }";
        const string Good = "using System.Linq; class Good { object M(string[] names) => names.OrderBy(n => n); int? Bad(string? a) => a?.CompareTo(\"b\"); int Again(string a) => a.CompareTo(\"b\"); }";
        const string Repaired = "using System.Linq; class Good { object M(string[] names) => names.OrderBy(n => n, System.StringComparer.Ordinal); int? Bad(string? a) => a?.CompareTo(\"b\"); int Again(string a) => string.Compare(a, \"b\", System.StringComparison.Ordinal); }";
        var token = TestContext.Current.CancellationToken;
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, token);
        using var workspace = new AdhocWorkspace();
        var solution = workspace.CurrentSolution;
        foreach (var (name, source) in new[] { ("Bad", Bad), ("Good", Good) })
        {
            solution = solution.AddProject(name, name, LanguageNames.CSharp).WithMetadataReferences(references)
                .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
                .AddDocument(name + ".cs", source, filePath: $"C:/repo/{name}.cs").Project.Solution;
        }

        // WHY: dotnet format takes the key from the fix of the first finding, and that one may have none.
        var fix = new SortedTextCodeFix();
        var context = new FixAllContext(Only("Bad", solution), fix, FixAllScope.Solution, codeActionEquivalenceKey: null!, [SortedTextAnalyzer.Id], new Found(), token);
        var action = await fix.GetFixAllProvider().GetFixAsync(context);
        var changed = (await action!.GetOperationsAsync(token)).OfType<ApplyChangesOperation>().Single().ChangedSolution;
        Assert.Equal(Bad, (await Only("Bad", changed).GetTextAsync(token)).ToString());
        Assert.Equal(Repaired, (await Only("Good", changed).GetTextAsync(token)).ToString());

        static Document Only(string project, Solution all) => all.Projects.Single(one => one.Name == project).Documents.Single();
    }

    private sealed class Found : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            await (await project.GetCompilationAsync(cancellationToken))!.WithAnalyzers([new SortedTextAnalyzer()]).GetAnalyzerDiagnosticsAsync(cancellationToken);

        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            var tree = await document.GetSyntaxTreeAsync(cancellationToken);
            return (await GetAllDiagnosticsAsync(document.Project, cancellationToken)).Where(found => found.Location.SourceTree == tree);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());
    }

    [Theory]
    [InlineData("", "", "System.StringComparer.Ordinal")]
    [InlineData("using System;\n", "", "StringComparer.Ordinal")]
    [InlineData("using System;\nclass StringComparer { }\n", "", "System.StringComparer.Ordinal")]
    [InlineData("namespace Own.System { class Nothing { } }\nnamespace Own {\n", "}", "global::System.StringComparer.Ordinal")]
    public Task The_fix_writes_a_name_that_means_the_right_type(string start, string end, string comparer) => Fixes(
        $"{start}class C {{ void M(global::System.Collections.Generic.List<string> list) {{ list.{{|DA0006:Sort()|}}; }} }}{end}",
        $"{start}class C {{ void M(global::System.Collections.Generic.List<string> list) {{ list.Sort({comparer}); }} }}{end}");

#if NET11_0_OR_GREATER
    // WHY: only the newest compiler, which the tests for net11.0 use, knows this syntax.
    [Theory]
    [InlineData("[ with(System.StringComparer.Ordinal), \"b\"]", 0)]
    [InlineData("[\"b\"]", 1)]
    public async Task A_comparer_in_a_collection_expression_of_CSharp_15_is_seen(string value, int findings)
    {
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, TestContext.Current.CancellationToken);
        var tree = CSharpSyntaxTree.ParseText($"class C {{ System.Collections.Generic.SortedSet<string> names = {value}; }}", new CSharpParseOptions(LanguageVersion.CSharp15));
        var code = CSharpCompilation.Create("test", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.DoesNotContain(code.GetDiagnostics(TestContext.Current.CancellationToken), found => found.Severity == DiagnosticSeverity.Error);
        Assert.Equal(findings, (await code.WithAnalyzers([new SortedTextAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)).Length);
    }
#endif

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public Task A_project_without_cultures_is_left_alone(string value) =>
        Verify(InMethod("names.OrderBy(n => n);"), settings: ("/.globalconfig", $"is_global = true\nbuild_property.InvariantGlobalization = {value}\n"));

    // WHY: this rule cannot see whether CA1310 runs at all, and two reports are better than none.
    [Theory]
    [InlineData("warning")]
    [InlineData("error")]
    [InlineData("none")]
    public Task CA1310_does_not_silence_this_rule(string severity) => Verify(
        InMethod("_ = \"a\".{|DA0006:CompareTo(\"b\")|}; _ = string.{|DA0006:Compare(\"a\", \"b\")|};"),
        fix: false,
        ("/.globalconfig", $"is_global = true\ndotnet_diagnostic.CA1310.severity = {severity}\n"));

    [Fact]
    public Task A_pragma_for_CA1310_does_not_silence_this_rule() => Verify(
        InMethod("\n#pragma warning disable CA1310\n_ = \"a\".{|DA0006:CompareTo(\"b\")|};\n#pragma warning restore CA1310\n"),
        fix: false,
        ("/.globalconfig", "is_global = true\ndotnet_diagnostic.CA1310.severity = warning\n"));

    [Theory]
    [InlineData("names.OrderBy(n => n);", "OrderBy", "pass StringComparer.Ordinal", true)]
    [InlineData("items.ToImmutableSortedDictionary(i => i.Name, i => i.Id);", "ToImmutableSortedDictionary", "pass StringComparer.Ordinal", true)]
    [InlineData("maybe?.Sort();", "Sort", "pass StringComparer.Ordinal", true)]
    [InlineData("_ = \"a\".CompareTo(\"b\");", "CompareTo", "call string.Compare with StringComparison.Ordinal", true)]
    [InlineData("_ = string.Compare(\"a\", \"b\", ignoreCase: true);", "Compare", "pass StringComparison.OrdinalIgnoreCase", true)]
    [InlineData("list.Sort(string.Compare);", "Compare", "pass string.CompareOrdinal", true)]
    [InlineData("items.OrderBy(i => (i.Id, i.Name));", "OrderBy", "sort by each part on its own, and pass StringComparer.Ordinal for the text", false)]
    [InlineData("string? a = null; _ = a?.CompareTo(\"b\");", "CompareTo", "call string.Compare with StringComparison.Ordinal", false)]
    [InlineData("Item? item = null; _ = item?.Name.CompareTo(\"b\");", "CompareTo", "call string.Compare with StringComparison.Ordinal", false)]
    [InlineData("Item? item = null; _ = item?.Tags[0].CompareTo(\"b\");", "CompareTo", "call string.Compare with StringComparison.Ordinal", false)]
    [InlineData("string[]? tags = null; _ = tags?[0].CompareTo(\"b\");", "CompareTo", "call string.Compare with StringComparison.Ordinal", false)]
    [InlineData("_ = from item in items orderby item.Name select item;", "OrderBy", "pass StringComparer.Ordinal", false)]
    [InlineData("names.OrderBy(\n#if DEBUG\n    n => n\n#else\n    n => n + \"b\"\n#endif\n    );", "OrderBy", "pass StringComparer.Ordinal", false)]
    public async Task The_message_says_what_to_do_and_names_the_command_only_where_it_can_help(string statement, string name, string advice, bool hasCommand)
    {
        var shown = await RuleTest<SortedTextAnalyzer>.MessageAsync(InMethod(statement));

        var command = hasCommand ? ", or try 'dotnet format analyzers --diagnostics DA0006 --severity warn'" : "";
        Assert.Equal($"The order of this text depends on the culture of the computer, because '{name}' is not told how to compare: 'ch' comes after 'h' on a Czech one. Fix: {advice}{command}.", shown);
        Assert.True(shown.Length < 300, $"The message has {shown.Length} characters.");
    }

    // WHY: dotnet format skips generated files, so its command would do nothing there.
    [Fact]
    public async Task The_message_in_a_generated_file_does_not_name_the_command()
    {
        var found = Assert.Single(await RuleTest<SortedTextAnalyzer>.FindAsync("/repo/src/Template.g.cs", "// <auto-generated/>\n" + InMethod("names.OrderBy(n => n);")));

        Assert.EndsWith("Fix: pass StringComparer.Ordinal.", found.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void The_example_in_the_message_is_true()
    {
        Assert.True(string.Compare("ch", "h", ignoreCase: false, CultureInfo.GetCultureInfo("cs-CZ")) > 0);
        Assert.True(string.Compare("ch", "h", ignoreCase: false, CultureInfo.GetCultureInfo("en-US")) < 0);
    }

    private static string InMethod(string statement) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Linq;

        public static class Own { public static void OrderBy(string name) { } }
        public record Item(int Id, string Name, char Sign, string[] Tags);

        public class Orders
        {
            public void Run(IEnumerable<string> names, List<string> list, List<string>? maybe, string[] array, int[] numbers, Item[] items)
            {
                {{statement}}
            }
        }
        """;

    private static Task Verify(string source, bool fix = true, params (string Path, string Content)[] settings) =>
        fix ? Fixes(source, source, settings) : RuleTest<SortedTextAnalyzer>.VerifyAsync(source, settings);

    private static Task Fixes(string source, string expected, params (string Path, string Content)[] settings)
    {
        var test = new CSharpCodeFixTest<SortedTextAnalyzer, SortedTextCodeFix, DefaultVerifier>
        {
            TestCode = source,
            FixedCode = expected,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net90,
        };
        test.SolutionTransforms.Add((solution, project) =>
            solution.WithProjectParseOptions(project, ((CSharpParseOptions)solution.GetProject(project)!.ParseOptions!).WithLanguageVersion(LanguageVersion.Latest)));
        foreach (var (path, content) in settings)
        {
            test.TestState.AnalyzerConfigFiles.Add((path, content));
        }

        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}
