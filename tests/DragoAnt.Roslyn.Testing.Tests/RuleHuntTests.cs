using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DragoAnt.Roslyn.Testing.Tests;

public sealed class RuleHuntTests
{
    private const string Big = """
        using System;

        namespace Shop;

        public class Cart
        {
            public int Count { get; set; }

            public int Add(int number)
            {
                Count += number;
                return bad(number);
            }

            private static int bad(int number) => number;
        }

        public class Other
        {
            public void Nothing()
            {
            }
        }
        """;

    private static readonly Fix ToGood = new(_ => "good");

    [Fact]
    public async Task A_good_rule_passes_every_check()
    {
        var found = await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, new RuleHuntOptions
        {
            NothingLeft = true,
            NoNewErrors = true,
            Check = (before, after) => after.Should().Be(before.Replace("bad", "good", StringComparison.Ordinal)),
        });

        found.Should().Be(2);
    }

    [Fact]
    public async Task A_rule_that_throws_is_shown_with_file_seed_and_the_smallest_code()
    {
        var rule = new Rule(model => model.SyntaxTree.ToString().Contains("bad(number)", StringComparison.Ordinal) ? throw new InvalidOperationException("boom") : []);

        var failure = await Fails(() => RuleHunt.RunAsync(rule, null, Big, new RuleHuntOptions { File = "src/Cart.cs", Seed = 7 }));

        failure.InnerException.Should().BeOfType<InvalidOperationException>();
        failure.Message.Should().StartWith("The rule threw System.InvalidOperationException: boom")
            .And.Contain("File: src/Cart.cs, seed: 7.")
            .And.Contain("The code as a C# string: \"")
            .And.Contain("return bad(number);")
            .And.NotContain("namespace").And.NotContain("Count").And.NotContain("class Other");
    }

    [Fact]
    public async Task The_code_of_a_failure_fails_again_when_it_runs_alone()
    {
        var rule = Rule.Word("bad");
        var fix = new Fix(_ => "x bad");
        var failure = await Fails(() => RuleHunt.RunAsync(rule, fix, Big));

        var literal = failure.Message.Split("The code as a C# string: ")[1].Trim();
        var code = (string)((LiteralExpressionSyntax)SyntaxFactory.ParseExpression(literal)).Token.Value!;

        code.Length.Should().BeLessThan(Big.Length / 3);
        (await Fails(() => RuleHunt.RunAsync(rule, fix, code))).Message.Should().StartWith("The fix changed the code again");
    }

    [Fact]
    public async Task A_fix_that_throws_fails()
    {
        var failure = await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(_ => throw new InvalidOperationException("boom")), Big));

        failure.Message.Should().StartWith("The fix threw System.InvalidOperationException: boom");
    }

    [Fact]
    public async Task Findings_that_depend_on_the_line_ends_fail()
    {
        var rule = new Rule(model => Rule.Places(model.SyntaxTree.ToString(), "\r\n").Take(1));

        (await Fails(() => RuleHunt.RunAsync(rule, null, Big))).Message.Should().StartWith("The findings depend on the line ends.").And.Contain("Only with CRLF: T1 at ");
    }

    [Fact]
    public async Task A_fix_that_changes_more_the_second_time_fails() =>
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(bad => bad + "bad"), Big))).Message.Should().StartWith("The fix changed the code again when it ran a second time.");

    [Fact]
    public async Task Changed_tokens_fail_and_changed_comments_do_not()
    {
        var options = new RuleHuntOptions { SameTokens = true };

        await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, "class C { } // bad", options);

        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, options))).Message
            .Should().StartWith("The fix changed the code itself: 'bad' is now 'good'.").And.Contain("After the fix:");
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, "#if bad\n#endif", options))).Message.Should().Contain("'#if bad' is now '#if good'");
    }

    [Theory]
    [InlineData("#pragma warning disable CS0169\nclass C { }", "class C { }\n#pragma warning disable CS0169")]
    [InlineData("#nullable disable\nclass C { string a; }\nclass D { }", "class C { string a; }\n#nullable disable\nclass D { }")]
    [InlineData("class C\n{\n#if X\n    off\n#endif\n    int a;\n}", "class C\n{\n    int a;\n#if X\n    off\n#endif\n}")]
    public async Task Code_that_moves_across_a_directive_fails(string before, string after) =>
        (await Fails(() => RuleHunt.RunAsync(new Rule(model => [new TextSpan(0, model.SyntaxTree.Length)]), new Fix(_ => after), before, new RuleHuntOptions { SameTokens = true })))
            .Message.Should().StartWith("The fix changed the code itself: ").And.NotContain("''");

    [Theory]
    [InlineData("@\"a\nb\"")]
    [InlineData("$@\"a\nb{1}\"")]
    [InlineData("\"\"\"\n    a\n    b\n    \"\"\"")]
    public async Task Other_line_ends_in_a_string_fail(string text)
    {
        var source = $"class C {{ string a = {text}; }}";
        var options = new RuleHuntOptions { SameTokens = true };
        var rule = new Rule(model => [new TextSpan(0, model.SyntaxTree.Length)]);

        await RuleHunt.RunAsync(rule, new Fix(code => code.TrimEnd() + " "), source, options);

        (await Fails(() => RuleHunt.RunAsync(rule, new Fix(code => code.ReplaceLineEndings("\n").TrimEnd() + " "), source, options)))
            .Message.Should().StartWith("The fix changed the code itself: ").And.Contain("\\r\\n");
    }

    [Fact]
    public async Task A_new_compiler_error_fails_and_an_old_one_does_not()
    {
        var options = new RuleHuntOptions { NoNewErrors = true };

        await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, "class C { missing bad; }", options);

        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, "class C { int bad; int good; }", options))).Message.Should().StartWith("The fix brought a compiler error: CS0102 at ");
    }

    [Fact]
    public async Task An_error_with_another_text_is_new_even_when_one_with_its_id_goes() =>
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, "class C { int A() { return bad; } }", new RuleHuntOptions { NoNewErrors = true })))
            .Message.Should().StartWith("The fix brought a compiler error: CS0103 at ").And.Contain("'good'");

    [Fact]
    public async Task Each_fix_answers_only_for_the_findings_that_offered_it()
    {
        const string Source = "class C { int bad1; int bad2; }";
        var options = new RuleHuntOptions { NothingLeft = true, AllowFindingsWithoutFix = true };

        (await RuleHunt.RunAsync(Rule.Word("bad"), ByNumber(_ => "good"), Source, options)).Should().Be(2);

        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ByNumber(bad => "x" + bad), Source, options))).Message.Should().StartWith("The rule still reports after the fix: T1 at ");
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(_ => "good") { Key = rest => rest[3] == '1' ? "1" : null }, Source, options))).Message
            .Should().StartWith("The rule still reports after the fix: T1 at ");

        static Fix ByNumber(Func<string, string> replace) => new(replace) { Key = rest => rest[..4] };
    }

    [Fact]
    public async Task Only_the_first_twenty_different_fixes_run()
    {
        var runs = 0;
        var fix = new Fix(_ =>
        {
            Interlocked.Increment(ref runs);
            return "good";
        })
        { Key = rest => rest.Split(';')[0] };

        await RuleHunt.RunAsync(Rule.Word("bad"), fix, $"class C {{ {string.Concat(Enumerable.Range(0, 60).Select(number => $"int bad{number};"))} }}", new RuleHuntOptions { NothingLeft = true });

        runs.Should().Be(2 * 20);
    }

    [Fact]
    public async Task A_fix_that_is_never_offered_fails_unless_it_is_allowed()
    {
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(), Big))).Message.Should().StartWith("The fix says that it fixes T1 and is offered for none of its findings.");

        (await RuleHunt.RunAsync(Rule.Word("bad"), new Fix(), Big, new RuleHuntOptions { AllowFindingsWithoutFix = true })).Should().Be(2);
        (await RuleHunt.RunAsync(Rule.Word("bad"), new Fix(_ => "good") { Key = rest => rest.StartsWith("bad(number);", StringComparison.Ordinal) ? "call" : null }, Big)).Should().Be(2);
        (await RuleHunt.RunAsync(Rule.Word("bad"), new Fix(), "class C { }")).Should().Be(0);
    }

    [Fact]
    public async Task A_finding_that_stays_fails_with_and_without_an_offered_fix()
    {
        var options = new RuleHuntOptions { NothingLeft = true };

        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(bad => bad + " "), Big, options))).Message.Should().StartWith("The rule still reports after the fix: T1 at ");
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(), Big, new RuleHuntOptions { NothingLeft = true, AllowFindingsWithoutFix = true }))).Message.Should().StartWith("The rule still reports after the fix: T1 at ");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_fix_that_changes_nothing_fails(bool withFixAll) =>
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(bad => bad) { WithFixAll = withFixAll }, Big))).Message.Should().StartWith("The fix is offered and changes nothing when");

    [Fact]
    public async Task A_fix_may_change_another_file_only()
    {
        var fix = new Fix(bad => bad) { WithFixAll = false, Elsewhere = document => document.Project.AddAdditionalDocument("names.txt", "bad").Project.GetDocument(document.Id)! };

        (await RuleHunt.RunAsync(Rule.Word("bad"), fix, "class bad { }")).Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_finding_may_stay_when_the_fix_did_its_part(bool withFixAll) =>
        await RuleHunt.RunAsync(new Rule(model => [new TextSpan(0, model.SyntaxTree.Length)]), new Fix(code => code.Contains("// why?", StringComparison.Ordinal) ? code : "// why?\n" + code) { WithFixAll = withFixAll }, "class C { }");

    [Fact]
    public async Task A_fix_for_another_rule_is_refused()
    {
        var fix = new Fix(_ => throw new InvalidOperationException("never runs")) { Id = "OTHER" };

        await FluentActions.Awaiting(() => RuleHunt.RunAsync(Rule.Word("bad"), fix, Big)).Should().ThrowAsync<ArgumentException>().WithMessage("The fix is for OTHER and the rule reports T1*");
        await FluentActions.Awaiting(() => RuleHunt.RunBrokenAsync(Rule.Word("bad"), fix, Big)).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task An_own_check_fails_with_its_own_message()
    {
        var failure = await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, new RuleHuntOptions
        {
            Check = (_, after) => after.Should().NotContain("good", "it is my rule"),
        }));

        failure.Message.Should().StartWith("The own check failed: ").And.Contain("it is my rule");
        failure.InnerException.Should().NotBeNull();
    }

    [Fact]
    public async Task Every_offered_fix_is_checked() =>
        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(_ => "good", _ => throw new InvalidOperationException("second")), Big))).Message.Should().Contain("second");

    [Fact]
    public async Task A_fix_without_fix_all_runs_finding_by_finding()
    {
        await RuleHunt.RunAsync(Rule.Word("bad"), new Fix(_ => "good") { WithFixAll = false }, Big, new RuleHuntOptions { NothingLeft = true });

        (await Fails(() => RuleHunt.RunAsync(Rule.Word("bad"), new Fix(bad => bad + "bad") { WithFixAll = false }, Big))).Message.Should().StartWith("The fix does not come to an end");
    }

    [Fact]
    public async Task A_rule_that_is_off_by_default_runs() => (await RuleHunt.RunAsync(Rule.Word("bad", enabled: false), ToGood, Big)).Should().Be(2);

    [Fact]
    public async Task A_semantic_rule_sees_the_references()
    {
        const string Source = "class C { System.Text.StringBuilder a; }";
        var rule = new Rule(model => model.SyntaxTree.GetRoot().DescendantNodes().OfType<QualifiedNameSyntax>()
            .Where(name => model.GetTypeInfo(name).Type is { TypeKind: TypeKind.Class, Name: "StringBuilder" }).Select(name => name.Span));

        (await RuleHunt.RunAsync(rule, null, Source)).Should().Be(1);
        (await RuleHunt.RunAsync(rule, null, Source, new RuleHuntOptions { References = [] })).Should().Be(0);
    }

    [Fact]
    public async Task A_rule_that_hangs_fails_after_the_time_limit()
    {
        using var stop = new ManualResetEventSlim();
        var rule = new Rule(_ =>
        {
            stop.Wait(CancellationToken.None);
            return [];
        });
        var watch = Stopwatch.StartNew();
        try
        {
            (await Fails(() => RuleHunt.RunAsync(rule, null, Big, new RuleHuntOptions { Timeout = TimeSpan.FromSeconds(0.5) }))).Message
                .Should().StartWith("The rule did not end in 0.5 seconds.");
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
        }
        finally
        {
            stop.Set();
        }
    }

    [Fact]
    public async Task A_cancelled_run_is_cancelled_and_not_a_failure() =>
        await FluentActions.Awaiting(() => RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, cancellationToken: new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();

    [Fact]
    public async Task Checks_of_the_fixed_code_need_a_fix() =>
        await FluentActions.Awaiting(() => RuleHunt.RunAsync(Rule.Word("bad"), null, Big, new RuleHuntOptions { NothingLeft = true })).Should().ThrowAsync<ArgumentException>();

    [Fact]
    public async Task The_change_runs_first_and_the_same_file_gives_the_same_numbers()
    {
        List<int> numbers = [];
        RuleHuntOptions Options(string file, int seed = 0) => new()
        {
            File = file,
            Seed = seed,
            Change = (source, random) =>
            {
                numbers.Add(random.Next());
                return source + "// bad";
            },
        };

        (await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, Options("a.cs"))).Should().Be(3);
        await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, Options("a.cs"));
        await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, Options("b.cs"));
        await RuleHunt.RunAsync(Rule.Word("bad"), ToGood, Big, Options("a.cs", seed: 5));

        numbers[1].Should().Be(numbers[0]);
        numbers.Distinct().Should().HaveCount(3);
    }

    [Fact]
    public async Task Broken_code_finds_a_rule_that_trusts_the_tree()
    {
        var rule = new Rule(model => model.SyntaxTree.GetRoot().DescendantNodes().OfType<ReturnStatementSyntax>()
            .Select(statement => statement.SemicolonToken.IsMissing ? throw new InvalidOperationException("no semicolon") : statement.Span));
        await RuleHunt.RunAsync(rule, null, Big);

        List<string> messages = [];
        for (var seed = 0; seed < 60; seed++)
        {
            try
            {
                await RuleHunt.RunBrokenAsync(rule, null, Big, new RuleHuntOptions { File = "Cart.cs", Seed = seed });
            }
            catch (RoslynTestingException failure)
            {
                messages.Add(failure.Message);
            }
        }

        messages.Should().NotBeEmpty().And.OnlyContain(message => message.StartsWith("The rule threw System.InvalidOperationException: no semicolon", StringComparison.Ordinal))
            .And.Contain(message => message.Contains(", cut in the middle.", StringComparison.Ordinal))
            .And.Contain(message => message.Contains(", tokens dropped.", StringComparison.Ordinal))
            .And.OnlyContain(message => !message.Contains("class Other", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Broken_code_runs_the_fix_too_and_leaves_an_empty_file_alone()
    {
        (await Fails(() => RuleHunt.RunBrokenAsync(Rule.Word("bad"), new Fix(_ => throw new InvalidOperationException("boom")), Big))).Message.Should().StartWith("The fix threw");
        await RuleHunt.RunBrokenAsync(Rule.Word("bad"), ToGood, string.Empty);
        await RuleHunt.RunBrokenAsync(Rule.Word("bad"), ToGood, ";");
    }

    [Theory]
    [InlineData("// only a comment\n#pragma warning disable")]
    [InlineData("/")]
    [InlineData("")]
    public async Task Broken_code_runs_the_rule_over_a_file_without_tokens(string source)
    {
        var runs = 0;
        var rule = new Rule(_ =>
        {
            runs++;
            return [];
        });

        await RuleHunt.RunBrokenAsync(rule, null, source);

        runs.Should().BePositive();
    }

    [Fact]
    public void Salt_needs_a_piece() =>
        FluentActions.Invoking(() => RuleHunt.Salt(Big, new Random(1), [])).Should().ThrowExactly<ArgumentException>().WithMessage("Give at least one piece*");

    [Fact]
    public void Salt_puts_pieces_between_tokens_and_keeps_the_tokens()
    {
        var salted = RuleHunt.Salt(Big, new Random(1), ["/* x */", "\n// x\n", "x"]);

        salted.Should().Contain("/* x */").And.Contain("// x");
        SyntaxFactory.ParseTokens(salted).Select(token => token.Text).Should().Equal(SyntaxFactory.ParseTokens(Big).Select(token => token.Text));
    }

    [Fact]
    public void Files_are_the_sources_of_a_folder_without_build_output()
    {
        var folder = Directory.CreateTempSubdirectory("rule-hunt").FullName;
        try
        {
            FluentActions.Invoking(() => RuleHunt.Files(folder)).Should().Throw<RoslynTestingException>();
            foreach (var file in new[] { "b.cs", "a/obin.cs", "a/bin/x.cs", "obj/y.cs", "a/readme.md" })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
                File.WriteAllText(Path.Combine(folder, file), string.Empty);
            }

            RuleHunt.Files(folder).Should().Equal("a/obin.cs", "b.cs");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<RoslynTestingException> Fails(Func<Task> run) => (await FluentActions.Awaiting(run).Should().ThrowAsync<RoslynTestingException>()).Which;
}
