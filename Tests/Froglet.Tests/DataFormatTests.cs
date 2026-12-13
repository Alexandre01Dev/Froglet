using System.Text.Json;
using Froglet.StandardLibrary.Data;
using Xunit;

namespace Froglet.Tests;

public sealed class DataFormatTests
{
    [Theory]
    [InlineData("csv", "id,name,price\n1,potion,25\n2,\"tea, green\",5")]
    [InlineData("ini", "[audio]\nvolume=80")]
    [InlineData("toml", "[window]\nwidth = 1280")]
    [InlineData("kdl", "server port=8080")]
    [InlineData("xml", "<game><lives>3</lives></game>")]
    [InlineData("yaml", "player:\n  speed: 12")]
    [InlineData("csv", "id,text\r\n001,\"a\"\"b\nc\"\r\n")]
    [InlineData("xml", "<game id=\"hero\"><tag>A</tag><tag>B</tag></game>")]
    [InlineData("yaml", "values: [2, true, '42', null]")]
    [InlineData("toml", "values = [1,2,3]")]
    public void WritersPreserveValues(string format, string text)
    {
        var before = DataFormats.Read(format, text);
        string encoded = DataFormats.Write(format, before);
        var after = DataFormats.Read(format, encoded);
        Assert.True(JsonElement.DeepEquals(before, after), $"{before} -> {encoded} -> {after}");
    }

    [Theory]
    [InlineData("csv", "a,a\nx,y")]
    [InlineData("csv", "a,b\nx")]
    [InlineData("csv", "a\n\"x")]
    [InlineData("csv", "a\na\"x")]
    [InlineData("yaml", "a: &x [*x]")]
    [InlineData("yaml", "x: !unsafe data")]
    [InlineData("ini", "[a]\nb=1\nb=2")]
    [InlineData("xml", "<!DOCTYPE a><a/>")]
    [InlineData("kdl", "a {")]
    [InlineData("toml", "a = [")]
    public void RefuseInvalidData(string format, string text) =>
        Assert.ThrowsAny<Exception>(() => DataFormats.Read(format, text));
}
