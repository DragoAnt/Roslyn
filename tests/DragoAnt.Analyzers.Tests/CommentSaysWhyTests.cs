using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class CommentSaysWhyTests
{
    [Fact]
    public Task A_comment_on_its_own_line_goes_with_its_line() => Fixes(
        """
        public class Cart
        {
            {|DA0001:// Adds the item|}
            public void Add(int id) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Fact]
    public Task Lines_below_each_other_are_one_comment() => Fixes(
        """
        public class Cart
        {
            {|DA0001:// Adds the item
            // to the cart|}
            public void Add(int id) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Theory]
    [InlineData("// WHY: the order service rejects more than five\n    // since 2024")]
    [InlineData("// TODO: ask the order team")]
    public Task A_reason_below_an_empty_comment_stays(string reason) => Fixes(
        $"public class Cart\n{{\n    {{|DA0001:// The limit|}}\n    {reason}\n    public int Limit = 5;\n}}\n",
        $"public class Cart\n{{\n    {reason}\n    public int Limit = 5;\n}}\n");

    [Fact]
    public Task Behind_code_the_code_stays() => Fixes(
        """
        public class Cart
        {
            public int Limit = 5; {|DA0001:// five|}
            public int Size = 1; {|DA0001:// one|}
        }
        """,
        """
        public class Cart
        {
            public int Limit = 5;
            public int Size = 1;
        }
        """);

    [Fact]
    public Task Inside_a_line_the_code_stays() => Fixes(
        """
        public class Cart
        {
            public void Add(int id {|DA0001:/* of the item */|}) { }
        }
        """,
        """
        public class Cart
        {
            public void Add(int id) { }
        }
        """);

    [Theory]
    [InlineData("                          // more than five")]
    [InlineData("              // more than five")]
    [InlineData("    // more than five")]
    [InlineData("\t\t\t// more than five\n\t\t\t// since 2024")]
    public Task A_reason_behind_code_goes_on_below_in_any_column(string below) => Fixes(
        $"public class Cart\n{{\n    public int {{|DA0001:/* count */|}} Limit = 5; // WHY: the order service rejects\n{below}\n    public int Size = 1;\n}}\n",
        $"public class Cart\n{{\n    public int Limit = 5; // WHY: the order service rejects\n{below}\n    public int Size = 1;\n}}\n");

    [Fact]
    public Task A_comment_after_a_reason_behind_code_and_an_empty_line_is_its_own() => Fixes(
        """
        public class Cart
        {
            public int Limit = 5; // WHY: the order service rejects more

            {|DA0001:// The size|}
            public int Size = 1; // WHY: one box
            public int Weight = 2; {|DA0001:// two
            // kilograms|}
            public int Height = 3; {|DA0001:// three|}
            // WHY: the shelf is low
            public int Width = 4;
        }
        """,
        """
        public class Cart
        {
            public int Limit = 5; // WHY: the order service rejects more

            public int Size = 1; // WHY: one box
            public int Weight = 2;
            public int Height = 3;
            // WHY: the shelf is low
            public int Width = 4;
        }
        """);

    [Theory]
    [InlineData("// WHY:")]
    [InlineData("/* WHY: */")]
    [InlineData("//// int size = 5;")]
    [InlineData("/////////////")]
    [InlineData("/**/")]
    [InlineData("/*** The limit ***/")]
    public Task Without_words_or_only_looking_like_documentation_it_goes(string comment) => Fixes(
        $"public class Cart\n{{\n    {{|DA0001:{comment}|}}\n    public int Limit = 5;\n}}\n",
        "public class Cart\n{\n    public int Limit = 5;\n}\n");

    [Fact]
    public Task Before_code_the_indentation_stays() => Fixes(
        "public class Cart\n{\n    {|DA0001:/* one */|} public int Limit = 5;\n}\n",
        "public class Cart\n{\n    public int Limit = 5;\n}\n");

    [Theory]
    [InlineData("    {|DA0001:/* x */|} // WHY: y\n", "    // WHY: y\n")]
    [InlineData("    {|DA0001:/* x */|}/* WHY: y */\n", "    /* WHY: y */\n")]
    [InlineData("    {|DA0001:/* a */|} {|DA0001:/* b */|} public int Limit = 5;\n", "    public int Limit = 5;\n")]
    [InlineData("\t{|DA0001:/* a */|}{|DA0001:/* b */|}\tpublic int Limit = 5;\n", "\tpublic int Limit = 5;\n")]
    [InlineData("    {|DA0001:/* a */|} /* WHY: y */ {|DA0001:/* b */|} public int Limit = 5;\n", "    /* WHY: y */ public int Limit = 5;\n")]
    [InlineData("    {|DA0001:/* a */|} {|DA0001:// b|}\n", "")]
    [InlineData("    {|DA0001:/* a\n       b */|} {|DA0001:/* c */|}\n", "")]
    [InlineData("    public int Limit = 5; {|DA0001:/* a */|} {|DA0001:// b|}\n", "    public int Limit = 5;\n")]
    public Task Several_comments_in_a_line_leave_the_indentation_and_no_empty_line(string line, string expected) => Fixes(
        $"public class Cart\n{{\n{line}    public int Size = 1;\n}}\n",
        $"public class Cart\n{{\n{expected}    public int Size = 1;\n}}\n");

    [Fact]
    public Task Behind_a_bracket_no_space_stays() => Fixes(
        "public class Cart\n{\n    public int Limit() { return System.Math.Abs({|DA0001:/* the limit */|} 5); }\n}\n",
        "public class Cart\n{\n    public int Limit() { return System.Math.Abs(5); }\n}\n");

    [Fact]
    public Task Code_without_a_space_behind_the_comment_does_not_join() => Fixes(
        """
        public class Cart
        {
            public int Limit() { return {|DA0001:/* the default */|}5; }
            public int Size() { int{|DA0001:/* one */|}size = 1; return size; }
        }
        """,
        """
        public class Cart
        {
            public int Limit() { return 5; }
            public int Size() { int size = 1; return size; }
        }
        """);

    [Theory]
    [InlineData("// WHY: the order service rejects more than five")]
    [InlineData("//WHY: the order service rejects more than five")]
    [InlineData("/* WHY: the order service rejects more than five */")]
    [InlineData("// WHY: the order service rejects\n    // more than five")]
    [InlineData("/// <summary>The most items.</summary>")]
    [InlineData("/** <summary>The most items.</summary> */")]
    [InlineData("// TODO: ask the order team")]
    [InlineData("// ReSharper disable once InconsistentNaming")]
    [InlineData("//lang=json")]
    [InlineData("/*\n     * WHY: the order service rejects\n     * more than five\n     */")]
    [InlineData("/*\r\n       TODO: ask the order team\r\n     */")]
    [InlineData("// WHY:\n    // the order service rejects more than five")]
    [InlineData("// csharpier-ignore")]
    [InlineData("// NOSONAR")]
    [InlineData("// cSpell:disable-next-line")]
    [InlineData("// Stryker disable once all")]
    [InlineData("// @formatter:off")]
    [InlineData("// editorconfig-checker-disable")]
    [InlineData("// prettier-ignore")]
    [InlineData("// pragma: allowlist secret")]
    public async Task What_is_allowed_is_not_reported(string comment)
    {
        var source = $"public class Cart\n{{\n    {comment}\n    public int Limit = 5;\n}}\n";

        await Verify(source);
        Assert.Empty(await WithoutDocumentationFile(source));
    }

    [Theory]
    [InlineData("SAFETY:, NOTE(perf):,my-tool-directive", "// SAFETY: the buffer is pinned")]
    [InlineData("SAFETY:, NOTE(perf):,my-tool-directive", "// NOTE(perf): called for every row\n    // of the table")]
    [InlineData("SAFETY:, NOTE(perf):,my-tool-directive", "//my-tool-directive")]
    [InlineData("SAFETY:, NOTE(perf):,my-tool-directive", "/* safety: the buffer is pinned */")]
    [InlineData("SAFETY:", "// NOSONAR")]
    [InlineData("SAFETY:", "// WHY: the order service rejects more than five")]
    [InlineData(" , // SAFETY: ,, ", "// SAFETY: the buffer is pinned")]
    [InlineData("SAFETY:", "{|DA0001:// The limit|}\n    // SAFETY: the buffer is pinned", "// SAFETY: the buffer is pinned")]
    [InlineData("SAFETY:", "{|DA0001:// NOTE: five|}", null)]
    [InlineData("", "{|DA0001:// The limit|}", null)]
    [InlineData(" , //, ", "{|DA0001:// The limit|}", null)]
    [InlineData("WHY:", "{|DA0001:// WHY:|}", null)]
    [InlineData("SAFETY: # ours, NOTE:", "{|DA0001:// NOTE: five|}", null)]
    [InlineData("SAFETY: ; ours, NOTE:", "{|DA0001:// NOTE: five|}", null)]
    public Task Prefixes_from_the_settings_stay_too(string prefixes, string comment, string? expected = "") => Fixes(
        $"public class Cart\n{{\n    {comment}\n    public int Limit = 5;\n}}\n",
        $"public class Cart\n{{\n{(expected is null ? "" : $"    {(expected.Length > 0 ? expected : comment)}\n")}    public int Limit = 5;\n}}\n",
        ("/.editorconfig", $"root = true\n[*.cs]\nDA0001.kept_prefixes = {prefixes}\n"));

    [Fact]
    public Task A_global_file_can_name_prefixes()
    {
        const string Source = "public class Cart\n{\n    // SAFETY: the buffer is pinned\n    public int Limit = 5;\n}\n";
        return Fixes(Source, Source, ("/.globalconfig", "is_global = true\nda0001.Kept_Prefixes = SAFETY:\n"));
    }

    [Fact]
    public Task The_nearest_folder_decides_which_prefixes_stay()
    {
        var test = new CSharpCodeFixTest<CommentSaysWhyAnalyzer, CommentSaysWhyCodeFix, DefaultVerifier> { ReferenceAssemblies = ReferenceAssemblies.NetStandard.NetStandard20 };
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", "root = true\n[*.cs]\nDA0001.kept_prefixes = SAFETY:\n[old/*.cs]\nDA0001.kept_prefixes =\n"));
        test.TestState.AnalyzerConfigFiles.Add(("/tools/.editorconfig", "[*.cs]\nDA0001.kept_prefixes = NOTE:\n"));
        foreach (var (path, comment, stays) in new[]
                 {
                     ("/Cart.cs", "// SAFETY: pinned", true),
                     ("/old/Order.cs", "// SAFETY: pinned", false),
                     ("/tools/Hammer.cs", "// NOTE: heavy", true),
                     ("/tools/Saw.cs", "// SAFETY: sharp", false),
                 })
        {
            var type = $"public class {Path.GetFileNameWithoutExtension(path)}\n{{\n";
            test.TestState.Sources.Add((path, type + (stays ? $"    {comment}\n" : $"    {{|DA0001:{comment}|}}\n") + "    public int Limit = 5;\n}\n"));
            test.FixedState.Sources.Add((path, type + (stays ? $"    {comment}\n" : "") + "    public int Limit = 5;\n}\n"));
        }

        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task The_header_of_a_file_and_text_in_a_string_are_not_reported() => Verify(
        """
        // Copyright (c) Contoso
        // Licensed under the MIT license

        public class Cart
        {
            public string Url = "https://contoso.com // no comment";
        }
        """);

#if NET11_0_OR_GREATER
    // WHY: only the newest compiler, which the tests for net11.0 use, knows this syntax.
    [Fact]
    public async Task Comments_in_the_syntax_of_CSharp_15_are_found()
    {
        var tree = CSharpSyntaxTree.ParseText(
            """
            public union Pet(Cat, /* one */ Dog);
            public closed record Gate;
            public static class Names
            {
                extension(IEnumerable<int> list) { public int this[int /* two */ index] => list.ElementAt(index); }
                public static HashSet<string> Set(string[] values) => [with(/* three */ StringComparer.Ordinal), .. values];
                public static void Walk(int[] cells)
                {
                    outer: foreach (var cell in cells) { continue /* four */ outer; }
                }
            }
            """,
            new CSharpParseOptions(LanguageVersion.CSharp15),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(tree.GetDiagnostics(TestContext.Current.CancellationToken));
        var found = await CSharpCompilation.Create("test", [tree]).WithAnalyzers([new CommentSaysWhyAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(4, found.Length);
    }
#endif

    [Fact]
    public async Task The_message_says_what_to_do_and_names_the_command()
    {
        var message = await RuleTest<CommentSaysWhyAnalyzer>.MessageAsync("class Cart\n{\n    // five\n    int limit = 5;\n}\n");

        Assert.Equal(
            "This comment gives no reason, and what the code does the code says itself. Fix: start it with 'WHY:' and the reason, or delete it. "
            + "This deletes every such comment: 'dotnet format analyzers --diagnostics DA0001 --severity warn'.",
            message);
        Assert.True(message.Length < 300, $"The message has {message.Length} characters.");
    }

    [Fact]
    public async Task Every_rule_has_a_page()
    {
        foreach (var rule in new CommentSaysWhyAnalyzer().SupportedDiagnostics)
        {
            var page = Path.Combine(Repository.Root, "docs", "rules", rule.Id + ".md");
            Assert.StartsWith($"# {rule.Id}: ", await File.ReadAllTextAsync(page), StringComparison.Ordinal);
            Assert.EndsWith($"/docs/rules/{rule.Id}.md", rule.HelpLinkUri, StringComparison.Ordinal);
        }
    }

    private static Task<System.Collections.Immutable.ImmutableArray<Diagnostic>> WithoutDocumentationFile(string source) =>
        CSharpCompilation
            .Create("test", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.None))])
            .WithAnalyzers([new CommentSaysWhyAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();

    private static Task Verify(string source) => Fixes(source, source);

    private static Task Fixes(string source, string expected, params (string Path, string Content)[] settings)
    {
        var test = new CSharpCodeFixTest<CommentSaysWhyAnalyzer, CommentSaysWhyCodeFix, DefaultVerifier>
        {
            TestCode = source,
            FixedCode = expected,
            ReferenceAssemblies = ReferenceAssemblies.NetStandard.NetStandard20,
        };
        foreach (var (path, content) in settings)
        {
            test.TestState.AnalyzerConfigFiles.Add((path, content));
        }

        return test.RunAsync();
    }
}
