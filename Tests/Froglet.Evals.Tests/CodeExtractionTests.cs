using Xunit;

namespace Froglet.Evals.Tests;

public sealed class CodeExtractionTests
{
    private static readonly string[] Fences = ["froglet", "flet"];

    [Fact]
    public void TakesTheBlockOfTheLanguage()
    {
        string reply = "Here:\n```python\nprint(2)\n```\nand\n```froglet\nprint(1)\n```\nDone.";
        Assert.Equal("print(1)\n", CodeExtraction.Extract(reply, Fences));
    }

    [Fact]
    public void TheLastBlockOfTheLanguageWins()
    {
        string reply = "```flet\nprint(1)\n```\nOops, corrected:\n```froglet\nprint(2)\n```";
        Assert.Equal("print(2)\n", CodeExtraction.Extract(reply, Fences));
    }

    [Fact]
    public void FallsBackToAnyBlock()
    {
        Assert.Equal("print(3)\n", CodeExtraction.Extract("```\nprint(3)\n```", Fences));
        Assert.Equal("print(4)\n", CodeExtraction.Extract("```kotlin\nprint(4)\n```", Fences));
    }

    [Fact]
    public void ReadsAReplyWithoutFenceAsTheCode()
    {
        Assert.Equal("print(5)\n", CodeExtraction.Extract("\r\nprint(5)\r\n", Fences));
    }

    [Fact]
    public void KeepsAnUnclosedFence()
    {
        Assert.Equal("print(6)\nprint(7)\n", CodeExtraction.Extract("```froglet\nprint(6)\nprint(7)", Fences));
    }

    [Fact]
    public void LongerFencesHoldShorterOnes()
    {
        string reply = "````froglet\nprint(1)\n```\nprint(2)\n````";
        Assert.Equal("print(1)\n```\nprint(2)\n", CodeExtraction.Extract(reply, Fences));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n")]
    [InlineData("```froglet\n```")]
    public void NothingToGradeIsNull(string reply)
    {
        Assert.Null(CodeExtraction.Extract(reply, Fences));
    }

    [Fact]
    public void FenceLanguageIsCaseInsensitive()
    {
        Assert.Equal("print(8)\n", CodeExtraction.Extract("```text\nnope\n```\n```Froglet\nprint(8)\n```", Fences));
    }
}
