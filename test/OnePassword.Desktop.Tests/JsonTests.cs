using System;
using System.Collections.Generic;
using Xunit;

namespace OnePassword.Desktop.Tests;

public class JsonTests
{
    [Theory]
    [InlineData("""{"a":[1,-2,18446744073709551615,1.5,true,false,null],"b":{"c":""}}""")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[[],{},[[]]]")]
    public void Keeps_the_data_unchanged(string text) => Assert.Equal(text, Json.Write(Json.Parse(text)));

    [Theory]
    [InlineData("quote \" and \\ backslash\\")]
    [InlineData("line\r\n\ttab \0 \u0001")]
    [InlineData("p\u00e4ss \u4e2d \U0001F511")]
    [InlineData("half \ud83d pair")]
    public void Keeps_text_unchanged(string text) => Assert.Equal(text, Json.Parse(Json.Write(text)));

    [Fact]
    public void Reads_escapes_and_spaces() => Assert.Equal("a/\u00e9\n", ((Dictionary<string, object?>)Json.Parse(" { \"k\" : \"a\\/\\u00E9\\n\" } ")!)["k"]);

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1,]")]
    [InlineData("\"open")]
    [InlineData("{} x")]
    [InlineData("tru")]
    [InlineData("\"\\u12\"")]
    [InlineData("{\"a\" 1}")]
    public void Rejects_invalid_text(string text) => Assert.Throws<FormatException>(() => Json.Parse(text));

    [Fact]
    public void Rejects_deep_nesting_instead_of_ending_the_process() => Assert.Throws<FormatException>(() => Json.Parse(new string('[', 100000)));

    [Fact]
    public void Does_not_show_the_text_in_an_error() =>
        Assert.DoesNotContain("hunter2", Assert.Throws<FormatException>(() => Json.Parse("\"hunter2")).Message);
}
