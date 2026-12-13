using System.Text.Json;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Data;
using Froglet.StandardLibrary.Dom;
using Froglet.Text;
using Froglet.Workbench;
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
    [InlineData("json", "{\"x\":1,\"x\":2}")]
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

    [Fact]
    public void RuntimeModulesShareStandardJsonHandles()
    {
        string file = Path.GetFullPath("../../../../../Examples/modular/data/runtime.flet", AppContext.BaseDirectory);
        StringWriter output = new();
        var host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new StandardJsonModule()).AddModule(new StandardDatasetModule())
            .AddModule(new StandardCsvModule()).AddModule(new StandardYamlModule()).AddModule(new StandardIniModule())
            .AddModule(new StandardXmlModule()).AddModule(new StandardTomlModule()).AddModule(new StandardKdlModule())
            .Build();
        var result = FletCompilation.Create(File.ReadAllText(file), file).Compile(host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        using var vm = new FletVirtualMachine(result.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.EndsWith("25\nfr\n", output.ToString().ReplaceLineEndings("\n"));
    }

    private static LoweredDocument Lower(string format, string text)
    {
        string id = "interop." + format;
        var entry = new WorkbenchLanguageEntry(id, AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, id), ["." + format]);
        return WorkbenchEngine.Lower(WorkbenchCatalog.Load(entry), SourceText.From(text, "test." + format));
    }

    [Theory]
    [InlineData("json", "{\"a_b\":1,\"a\":{\"b\":2}}")]
    [InlineData("json", "{\"list\":[1,\"two\"]}")]
    [InlineData("json", "{\"bad();\":1}")]
    [InlineData("json", "{\"for\":true}")]
    [InlineData("csv", "a,b\n1,2\ntrue,3")]
    [InlineData("dataset", "[{\"id\":1},{\"id\":1}]")]
    [InlineData("dataset", "[{\"id\":\"1\"},{\"id\":2}]")]
    [InlineData("dataset", "[{\"name\":\"potion\"}]")]
    [InlineData("dataset", "[]")]
    [InlineData("csv", "id,price")]
    public void AmbiguousModulesFailBeforeParsingFroglet(string format, string text)
    {
        var doc = Lower(format, text);
        Assert.Null(doc.Froglet);
        Assert.Equal("FLW1002", Assert.Single(doc.Diagnostics).Code);
    }

    [Fact]
    public void DataStringsStayLiteralAndMapToTheKey()
    {
        var doc = Lower("json", """{"name":"$amount\";print(0);","values":[1,2]}""");
        Assert.True(doc.IsClean, string.Join("\n", doc.Diagnostics));
        Assert.Contains("export const name = \"\\$amount\\\";print(0);\";", doc.Froglet);
        Assert.Contains("export fun values(): List<Int>", doc.Froglet);
        Assert.True(doc.Map!.TryMapToSource(new(doc.Froglet!.IndexOf("name", StringComparison.Ordinal), 4), out var span));
        Assert.Equal("name", doc.Source.GetText(span));
    }
}
