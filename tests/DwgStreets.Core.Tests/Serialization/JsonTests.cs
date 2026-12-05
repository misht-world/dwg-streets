using System.Linq;
using DwgStreets.Core.Serialization;
using Xunit;

namespace DwgStreets.Core.Tests.Serialization;

public class JsonTests
{
    [Fact]
    public void ParsesAllValueKinds()
    {
        var o = (JsonObject)JsonNode.Parse("{\"s\":\"a\\\"b\\u0416\",\"n\":-1.5e2,\"t\":true,\"f\":false,\"z\":null,\"a\":[1,2],\"o\":{}}");
        Assert.Equal("a\"bЖ", o.String("s"));
        Assert.Equal(-150, o.Number("n"));
        Assert.True(o.OptBool("t", false));
        Assert.False(o.OptBool("f", true));
        Assert.Null(o.OptString("z"));
        Assert.Equal(2, o.Array("a").Items.Count);
        Assert.Empty(o.Object("o").Items);
    }

    [Fact]
    public void RoundTripKeepsOrderAndValues()
    {
        var o = new JsonObject
        {
            ["b"] = new JsonNumber(3.5),
            ["a"] = new JsonString("Улица \"Новая\"\n"),
            ["list"] = new JsonArray(new JsonNode[] { new JsonObject { ["x"] = new JsonNumber(0.1) }, JsonNull.Instance }),
        };
        foreach (var indented in new[] { true, false })
        {
            var again = (JsonObject)JsonNode.Parse(o.ToJson(indented));
            Assert.Equal(new[] { "b", "a", "list" }, again.Items.Select(i => i.Key));
            Assert.Equal(3.5, again.Number("b"));
            Assert.Equal("Улица \"Новая\"\n", again.String("a"));
            Assert.Equal(0.1, ((JsonObject)again.Array("list").Items[0]).Number("x"));
        }
    }

    [Fact]
    public void NumbersRoundTripExactly()
    {
        foreach (var v in new[] { 0.1, 1.0 / 3, 1e-7, 123456789.123, -0.0 })
        {
            var text = new JsonNumber(v).ToJson();
            Assert.Equal(v, ((JsonNumber)JsonNode.Parse(text)).Value);
        }
    }

    [Fact]
    public void AllowsComments()
    {
        var o = (JsonObject)JsonNode.Parse("// заголовок\n{ /* блок */ \"a\": 1 // хвост\n}");
        Assert.Equal(1, o.Number("a"));
    }

    [Theory]
    [InlineData("{\"a\":}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("[1 2]")]
    [InlineData("\"open")]
    [InlineData("{} x")]
    [InlineData("tru")]
    [InlineData("{a:1}")]
    public void RejectsInvalid(string text) =>
        Assert.Throws<JsonException>(() => JsonNode.Parse(text));

    [Fact]
    public void ErrorMentionsLine()
    {
        var ex = Assert.Throws<JsonException>(() => JsonNode.Parse("{\n\"a\": 1,\n\"b\": ?\n}"));
        Assert.Contains("строка 3", ex.Message);
    }

    [Fact]
    public void TypedAccessorsReportField()
    {
        var o = (JsonObject)JsonNode.Parse("{\"w\":\"x\"}");
        var ex = Assert.Throws<JsonException>(() => o.Number("w"));
        Assert.Contains("\"w\"", ex.Message);
        Assert.Throws<JsonException>(() => o.String("missing"));
    }
}
