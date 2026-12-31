using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace DragoAnt.Analyzers.Tests;

public sealed class TextWithoutCultureTests
{
    [Theory]
    [InlineData("$\"x = {{|DA0007:number|}}\"")]
    [InlineData("$\"x = {{|DA0007:number|}:F2}\"")]
    [InlineData("$\"{{|DA0007:number|}} {{|DA0007:day|}}\"")]
    [InlineData("$\"{{|DA0007:maybe|}}\"")]
    [InlineData("$\"{{|DA0007:small|}}\"")]
    [InlineData("$\"{{|DA0007:money|}}\"")]
    [InlineData("$\"{{|DA0007:time|}}\"")]
    [InlineData("$\"{{|DA0007:time|}:yyyy-MM-dd}\"")]
    [InlineData("$\"{{|DA0007:offset|}}\"")]
    [InlineData("$\"{{|DA0007:day|}}\"")]
    [InlineData("$\"{{|DA0007:clock|}}\"")]
    [InlineData("$\"{{|DA0007:span|}:g}\"")]
    [InlineData("$\"{{|DA0007:any|}}\"")]
    [InlineData("$\"{{|DA0007:item|}}\"")]
    [InlineData("$\"{{|DA0007:value|}}\"")]
    [InlineData("\"x = \" + {|DA0007:number|}")]
    [InlineData("{|DA0007:number|} + \" m\"")]
    [InlineData("\"x\" + name + {|DA0007:any|} + count")]
    [InlineData("name += {|DA0007:number|}")]
    [InlineData("{|DA0007:number|}.ToString()")]
    [InlineData("{|DA0007:number|}.ToString(\"F2\")")]
    [InlineData("{|DA0007:time|}.ToString(\"yyyy-MM-dd\")")]
    [InlineData("{|DA0007:item|}.ToString()!")]
    [InlineData("{|DA0007:any|}.ToString()!")]
    [InlineData("string.Join(\", \", {|DA0007:numbers|})")]
    [InlineData("string.Join(\", \", {|DA0007:objects|})")]
    [InlineData("string.Join(\", \", {|DA0007:list|})")]
    [InlineData("string.Join(\", \", name, {|DA0007:number|})")]
    [InlineData("string.Concat({|DA0007:any|}, name)")]
    [InlineData("text.Append({|DA0007:number|}).ToString()")]
    [InlineData("text.Append({|DA0007:any|}).ToString()")]
    [InlineData("text.Append({|DA0007:time|}).ToString()")]
    [InlineData("text.Append($\"{{|DA0007:number|}}\").ToString()")]
    [InlineData("text.Insert(0, {|DA0007:money|}).ToString()")]
    [InlineData("text.AppendJoin(',', {|DA0007:numbers|}).ToString()")]
    [InlineData("text.AppendJoin(\", \", name, {|DA0007:number|}).ToString()")]
    [InlineData("Convert($\"{{|DA0007:number|}}\")")]
    [InlineData("FormattableString.Invariant($\"{Convert($\"{{|DA0007:number|}}\")}\")")]
    [InlineData("string.Join(\", \", numbers.Select(n => $\"{{|DA0007:n|}}\"))")]
    [InlineData("string.Join(\", \", objects.Select(o => {|DA0007:o|}.ToString()))")]
    [InlineData("any switch { string s => s, _ => {|DA0007:any|}.ToString()! }")]
    [InlineData("any is null ? \"\" : {|DA0007:any|}.ToString()!")]
    [InlineData("$\"{{|DA0007:any|}.ToString()}\"")]
    [InlineData("$\"{{|DA0007:time|}:HH:mm}\"")]
    [InlineData("$\"{{|DA0007:time|}:hhmm tt}\"")]
    [InlineData("$\"{{|DA0007:(Half)5|}}\"")]
    [InlineData("{|DA0007:number|}.ToString((IFormatProvider?)null)")]
    [InlineData("{|DA0007:number|}.ToString(\"F2\", null)")]
    [InlineData("{|DA0007:time|}.ToString(\"yyyyMMdd\", default(CultureInfo))")]
    [InlineData("string.Create(null, $\"{{|DA0007:number|}}\")")]
    [InlineData("text.Append(null, $\"{{|DA0007:number|}}\").ToString()")]
    [InlineData("string.Join(\", \", {|DA0007:any|}.ToString(), name)")]
    [InlineData("string.Join(\", \", new[] { {|DA0007:any|}.ToString(), name })")]
    [InlineData("text.AppendJoin(\", \", {|DA0007:any|}.ToString(), name).ToString()")]
    public Task Text_in_the_language_of_the_computer_is_reported(string expression) => Verify(Returning(expression));

    [Theory]
    [InlineData("$\"{count} {letter} {name} {id} {mode} {span} {yes}\"")]
    [InlineData("$\"{number:F0} {number:0} {number:000}\"")]
    [InlineData("$\"{time:O} {time:s} {time:u} {time:R} {day:o}\"")]
    [InlineData("$\"{span:c}\"")]
    [InlineData("$\"{anEnum} {aClass}\"")]
    [InlineData("$\"{text} {list}\"")]
    [InlineData("$\"{(object)name}\"")]
    [InlineData("FormattableString.Invariant($\"{number}\")")]
    [InlineData("string.Create(CultureInfo.InvariantCulture, $\"{number}\")")]
    [InlineData("string.Create(CultureInfo.InvariantCulture, $\"{number}\" + $\"{time}\")")]
    [InlineData("text.Append(CultureInfo.InvariantCulture, $\"{number}\").ToString()")]
    [InlineData("number.ToString(CultureInfo.InvariantCulture)")]
    [InlineData("time.ToString(\"O\")")]
    [InlineData("count.ToString() + letter + name + null")]
    [InlineData("string.Join(\", \", new[] { name })")]
    [InlineData("string.Join(\", \", name, count)")]
    [InlineData("string.Concat(name, count)")]
    [InlineData("text.Append(count).Append(name).Append(text).Append('c', 5).Append(id).ToString()")]
    [InlineData("text.Insert(0, count).ToString()")]
    [InlineData("text.AppendJoin(',', new[] { 1, 2 }).ToString()")]
    [InlineData("throw new InvalidOperationException($\"{number}\" + time + any)")]
    [InlineData("name ?? throw new OrderException(\"x\" + number.ToString())")]
    [InlineData("new OrderException($\"{number}\").Message")]
    [InlineData("throw Convert2($\"{number}\")")]
    [InlineData("mode.ToString()")]
    [InlineData("any.ToString() == name ? name : name")]
    [InlineData("Convert(any.ToString()!)")]
    [InlineData("$\"{time:HHmmss} {offset:HHmmss.fff} {clock:hh'h'mm} {time:%H}\"")]
    [InlineData("time.ToString(\"HHmmss\")")]
    [InlineData("new[] { any.ToString() }.Length.ToString()")]
    [InlineData("number.ToString(\"F0\", null)")]
    public Task What_is_the_same_everywhere_or_has_a_culture_is_fine(string expression) => Verify(Returning(expression));

    [Theory]
    [InlineData("Console.WriteLine($\"{number}\");")]
    [InlineData("Console.Error.WriteLine(\"x\" + number);")]
    [InlineData("Console.WriteLine(string.Join(\", \", numbers.Select(n => $\"{n}\")));")]
    [InlineData("System.Diagnostics.Debug.WriteLine($\"{number}\");")]
    [InlineData("logger.LogInformation($\"{number}\");")]
    [InlineData("logger.Warning(\"x\" + number);")]
    [InlineData("Log($\"{number}\");")]
    [InlineData("FormattableString sql = $\"SELECT {number}\";")]
    [InlineData("Sql($\"SELECT {number}\");")]
    [InlineData("numbers.AsQueryable().Select(n => $\"{n}\" + n + n.ToString());")]
    public Task Text_for_a_person_or_a_database_is_fine(string statement) => Verify(InMethod(statement));

    [Theory]
    [InlineData("Login($\"{{|DA0007:number|}}\");")]
    [InlineData("LogIn($\"{{|DA0007:number|}}\");")]
    [InlineData("name = \"x\" + {|DA0007:number|};")]
    [InlineData("System.IO.File.WriteAllText(name, $\"{{|DA0007:number|}}\");")]
    public Task Text_for_anything_else_is_reported(string statement) => Verify(InMethod(statement));

    [Fact]
    public Task An_exception_that_makes_its_own_message_is_fine() => Verify(
        """
        using System;
        public class LimitException(double limit) : Exception($"More than {limit}")
        {
            public override string Message => "More than " + limit;
        }
        """);

    [Fact]
    public Task Generated_code_is_left_alone() => Verify("// <auto-generated/>\n#nullable enable\n" + Returning("$\"{number}\""));

    [Fact]
    public Task A_project_without_cultures_is_left_alone() =>
        Verify(Returning("$\"{number}\" + number + number.ToString()"), ("/.globalconfig", "is_global = true\nbuild_property.InvariantGlobalization = true\n"));

    // WHY: this rule cannot see whether CA1305 runs at all, and two reports are better than none.
    [Theory]
    [InlineData("warning", "{|DA0007:number|}.ToString() + {|DA0007:time|}.ToString(\"d\") + {|DA0007:number|} + $\"{{|DA0007:number|}}\"")]
    [InlineData("error", "text.Append($\"{{|DA0007:number|}}\").Append({|DA0007:number|}).ToString()")]
    [InlineData("warning", "{|DA0007:any|}.ToString()!")]
    [InlineData("warning", "{|DA0007:item|}.ToString()!")]
    [InlineData("none", "{|DA0007:number|}.ToString()")]
    public Task CA1305_does_not_silence_this_rule(string severity, string expression) =>
        Verify(Returning(expression), ("/.editorconfig", $"root = true\n[*.cs]\ndotnet_diagnostic.CA1305.severity = {severity}\n"));

    [Fact]
    public Task A_pragma_for_CA1305_does_not_silence_this_rule() => Verify(
        InMethod("\n#pragma warning disable CA1305\nname = {|DA0007:number|}.ToString();\n#pragma warning restore CA1305\n"),
        ("/.globalconfig", "is_global = true\ndotnet_diagnostic.CA1305.severity = warning\n"));

    [Fact]
    public Task The_name_of_a_type_is_no_number() => Verify(
        """
        public class Plain
        {
            public override string ToString() => base.ToString()!;
            public string Both() => $"{base.ToString()} of 5";
        }

        public struct Value
        {
            public override string ToString() => base.ToString()!;
        }

        public class Next : Plain
        {
            public override string ToString() => base.ToString();
        }
        """);

    [Fact]
    public Task A_type_parameter_is_reported_only_when_a_number_or_a_date_fits() => Verify(
        """
        using System;
        using System.Collections.Generic;
        using System.Numerics;
        public interface IOwn { }
        public class Texts
        {
            public string Whole<T>(T value) where T : IBinaryInteger<T> => $"{value}" + value;
            public string Whole2<T>(T value) where T : struct, IBinaryInteger<T>, IFormattable => value.ToString()!;
            public string Whole3<T, TBase>(T value) where TBase : IBinaryInteger<TBase> where T : TBase => $"{value}";
            public string Own<T>(T value) where T : IOwn => $"{value}";
            public string Text<T>(T value) where T : IEnumerable<char> => $"{value}";
            public string Integer<T>(T value) where T : IEquatable<int> => $"{value}";
            public string Any<T>(T value) => $"{{|DA0007:value|}}";
            public string Number<T>(T value) where T : INumber<T> => $"{{|DA0007:value|}}";
            public string Money<T>(T value) where T : struct, IComparable<T>, IFormattable => "x" + {|DA0007:value|};
            public string Next<T, TBase>(T value) where TBase : INumber<TBase> where T : TBase => $"{{|DA0007:value|}}";
        }
        """);

    [Fact]
    public async Task Type_parameters_that_need_each_other_do_not_hang_the_rule()
    {
        var token = TestContext.Current.CancellationToken;
        var tree = CSharpSyntaxTree.ParseText("class C<T, U> where T : U where U : T { string M(T value) => $\"{value}\" + value; }", cancellationToken: token);
        var references = await ReferenceAssemblies.Net.Net90.ResolveAsync(LanguageNames.CSharp, token);
        var found = await CSharpCompilation.Create("test", [tree], references).WithAnalyzers([new TextWithoutCultureAnalyzer()]).GetAnalyzerDiagnosticsAsync(token);
        Assert.DoesNotContain(found, finding => finding.Id == "AD0001");
    }

    /// <summary>The texts themselves say which formats of a date are the same everywhere, and the rule has to agree.</summary>
    [Theory]
    [InlineData("HHmmss")]
    [InlineData("HHmmss.fffFF")]
    [InlineData("HH-mm-ss")]
    [InlineData("HH'h'mm")]
    [InlineData("HH\\:mm")]
    [InlineData("HHmmssK")]
    [InlineData("HHmmss zzz")]
    [InlineData("%H")]
    [InlineData("HH:mm")]
    [InlineData("HH/mm")]
    [InlineData("hhmm tt")]
    [InlineData("yyyyMMdd")]
    [InlineData("MMdd")]
    [InlineData("ddHH")]
    [InlineData("HHmm gg")]
    [InlineData("O")]
    [InlineData("s")]
    [InlineData("u")]
    [InlineData("R")]
    [InlineData("d")]
    [InlineData("t")]
    [InlineData("T")]
    [InlineData("G")]
    [InlineData("M")]
    [InlineData("y")]
    [InlineData("U")]
    public async Task A_format_is_fine_exactly_when_every_language_writes_the_same(string format)
    {
        var day = new DateTime(2026, 7, 9, 15, 4, 5, 120, DateTimeKind.Local);
        var texts = CultureInfo.GetCultures(CultureTypes.AllCultures).Select(culture => day.ToString(format, culture)).Distinct(StringComparer.Ordinal).Take(2).Count();
        var source = $$"""class C { string M(System.DateTime time) => time.ToString(@"{{format}}"); }""";
        Assert.Equal(texts == 1 ? 0 : 1, (await RuleTest<TextWithoutCultureAnalyzer>.FindAsync("C:/repo/C.cs", source)).Length);
    }

    [Theory]
    [InlineData("Names_razor.g.cs")]
    [InlineData("Names_razor.decl.g.cs")]
    public async Task Code_a_person_wrote_in_a_Razor_file_is_looked_at_there(string generated)
    {
        const string Source = """
            // <auto-generated/>
            class C
            {
                string Own(double width) => $"{width}";
            #line (5,15)-(5,40) 30 "C:/repo/Names.razor"
                string M(double width) => $"width: {width}px";
            #line default
            #line hidden
                string Own2(double width) => $"{width}";
            }
            """;
        var found = Assert.Single(await RuleTest<TextWithoutCultureAnalyzer>.FindAsync("Microsoft.CodeAnalysis.Razor.Compiler/Razor/" + generated, Source));
        var place = found.Location.GetMappedLineSpan();
        Assert.Equal(("C:/repo/Names.razor", 4), (place.Path, place.StartLinePosition.Line));
    }

    [Theory]
    [InlineData("$\"{number}\"", "The text of 'number' depends on the language of the computer: 1.5 is '1,5' on a German one. ")]
    [InlineData("$\"{time}\"", "The text of 'time' depends on the language of the computer: the order of its parts, the signs between them and even the year can differ. ")]
    [InlineData("$\"{any}\"", "The text of 'any' depends on the language of the computer: a number or a date in it looks different there. ")]
    public async Task The_message_says_what_to_do(string expression, string message) =>
        Assert.Equal(
            message + "Fix: format it with CultureInfo.InvariantCulture, or with CultureInfo.CurrentCulture if a person reads it.",
            await RuleTest<TextWithoutCultureAnalyzer>.MessageAsync(Returning(expression)));

    private static string Returning(string expression) => InClass($"return {expression};".Replace("return throw", "throw", StringComparison.Ordinal), "string");

    private static string InMethod(string statement) => InClass(statement, "void");

    private static string InClass(string statement, string result) =>
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Linq;
        using System.Text;

        public class OrderException(string message) : Exception(message);
        public class SomeClass { }
        public interface ILogger { void LogInformation(string text); void Warning(string text); }

        public class Orders<TItem>
        {
            private static string Convert(string text) => text;
            private static Exception Convert2(string text) => new OrderException(text);
            private static void Log(string text) { }
            private static void Login(string text) { }
            private static void LogIn(string text) { }
            private static void Sql(FormattableString text) { }

            public {{result}} Run<TValue, TClass, TEnum>(
                double number, float small, decimal money, double? maybe, DateTime time, DateTimeOffset offset, DateOnly day, TimeOnly clock, TimeSpan span,
                object any, TItem item, TValue value, TClass aClass, TEnum anEnum, int count, char letter, string name, Guid id, DayOfWeek mode, bool yes,
                double[] numbers, object[] objects, List<decimal> list, StringBuilder text, ILogger logger)
                where TValue : struct
                where TClass : SomeClass
                where TEnum : struct, Enum
            {
                {{statement}}
            }
        }
        """;

    private static Task Verify(string source, params (string Path, string Content)[] settings) => RuleTest<TextWithoutCultureAnalyzer>.VerifyAsync(source, settings);
}
