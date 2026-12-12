using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.WebMan;

public class WebManVersionTests
{
    [Theory]
    [InlineData("webMAN MOD 1.47.50g", "1.47.50e", 1)]
    [InlineData("1.47.50", "1.47.50e", -1)]
    [InlineData("1.47.50e", "1.47.50e", 0)]
    [InlineData("1.48", "1.47.50g", 1)]
    [InlineData("1.47.9", "1.47.50", -1)]
    [InlineData("1.47.50E", "1.47.50e", 0)]
    public void Compare(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(WebManVersion.Find(a)!.CompareTo(WebManVersion.Find(b))));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sem numero")]
    [InlineData("release 7")]
    public void Find_NoVersion_IsNull(string? text) => Assert.Null(WebManVersion.Find(text));

    [Fact]
    public void Find_KeepsTheTextForm() => Assert.Equal("1.47.50g", WebManVersion.Find("webMAN MOD 1.47.50g")!.ToString());
}
