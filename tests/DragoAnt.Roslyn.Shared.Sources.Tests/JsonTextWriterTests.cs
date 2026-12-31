using System.Text.Json;

namespace DragoAnt.Roslyn.Shared.Tests;

public sealed class JsonTextWriterTests
{
    [Fact]
    public void ItWritesNestedObjectsAndArrays()
    {
        var json = new JsonTextWriter()
            .WriteStartObject()
            .WriteString("name", "Northwind").WriteString("note", null)
            .WriteNumber("orders", 3_000_000_000).WriteBoolean("open", true)
            .WriteStartArray("tags").WriteStringValue("a").WriteStringValue(null).WriteEndArray()
            .WriteStartArray("lines").WriteStartObject().WriteEndObject().WriteStartObject().WriteBoolean("x", false).WriteEndObject().WriteEndArray()
            .WriteStartObject("empty").WriteEndObject()
            .WriteEndObject()
            .ToJson();

        json.Should().Be("""{"name":"Northwind","note":null,"orders":3000000000,"open":true,"tags":["a",null],"lines":[{},{"x":false}],"empty":{}}""");
    }

    [Theory]
    [InlineData("quote \" backslash \\ slash /")]
    [InlineData("\n\r\t\b\f\0\u001f\u007f\u2028")]
    [InlineData("é€😀 ;%3B$(Name)@(Item)")]
    [InlineData("")]
    public void AParserReadsTheSameTextBack(string text)
    {
        using var document = JsonDocument.Parse(new JsonTextWriter().WriteStartObject().WriteString(text, text).WriteEndObject().ToJson());

        var property = document.RootElement.EnumerateObject().Single();
        property.Name.Should().Be(text);
        property.Value.GetString().Should().Be(text);
    }

    [Fact]
    public void HalfACharacter_IsEscaped() =>
        new JsonTextWriter().WriteStringValue("a\ud83d").ToJson().Should().Be("\"a\\ud83d\"");

    [Fact]
    public void AValueInTheWrongPlace_Throws()
    {
        Action<JsonTextWriter>[] wrong =
        [
            w => w.WriteEndObject(),
            w => w.WriteString("name", "outside"),
            w => w.WriteStartObject().WriteEndArray(),
            w => w.WriteStartObject().WriteStringValue("no name"),
            w => w.WriteStartObject().WritePropertyName("a").WritePropertyName("b"),
            w => w.WriteStartObject().WritePropertyName("a").WriteEndObject(),
            w => w.WriteStartArray().WriteString("name", "in an array"),
            w => w.WriteStringValue("one").WriteStringValue("two"),
            w => w.WriteStartObject().ToJson(),
        ];

        wrong.Should().AllSatisfy(write => FluentActions.Invoking(() => write(new JsonTextWriter())).Should().Throw<InvalidOperationException>());
    }
}
