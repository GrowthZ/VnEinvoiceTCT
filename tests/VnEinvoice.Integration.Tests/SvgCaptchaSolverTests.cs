using System.IO;
using System.Text.Json;
using VnEinvoice.Desktop;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class SvgCaptchaSolverTests
{
    // Real hoadondientu CAPTCHAs (12/2026); expected text checked by eye against the rendered images.
    public static TheoryData<string, string> Samples()
    {
        var data = new TheoryData<string, string>();
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/gdt-captcha-samples.json"));
        foreach (var sample in JsonSerializer.Deserialize<Sample[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)
            data.Add(sample.Text, sample.Svg);
        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Solve_PortalSample_ReadsExactText(string expected, string svg) =>
        Assert.Equal(expected, SvgCaptchaSolver.Solve(svg));

    [Fact]
    public void Solve_UnknownGlyph_ReturnsNull()
    {
        const string svg = "<svg viewBox=\"0,0,200,40\"><path d=\"M10 10 L30 10 L30 30 Z\" fill=\"#000\"/></svg>";
        Assert.Null(SvgCaptchaSolver.Solve(svg));
    }

    [Fact]
    public void Solve_OneGlyphAltered_ReturnsNullInsteadOfGuessing()
    {
        var svg = Samples().First()[1].ToString()!;
        var altered = svg.Replace("Z\"/>", "L1 1Z\"/>");
        Assert.NotEqual(svg, altered);
        Assert.Null(SvgCaptchaSolver.Solve(altered));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<html/>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x \"y\">]><svg/>")]
    public void Solve_InvalidInput_ReturnsNull(string svg) => Assert.Null(SvgCaptchaSolver.Solve(svg));

    private sealed record Sample(string Text, string Svg);
}
