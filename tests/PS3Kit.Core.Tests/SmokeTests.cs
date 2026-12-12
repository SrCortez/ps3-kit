namespace PS3Kit.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void Smoke_ProjectBuilds()
    {
        Assert.Equal("PS3 Kit", ProductInfo.Name);
    }
}