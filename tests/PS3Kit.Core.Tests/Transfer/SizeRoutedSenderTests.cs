using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Tests.Transfer;

public sealed class SizeRoutedSenderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-route-" + Guid.NewGuid().ToString("N"));

    public SizeRoutedSenderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Named(string name) : ISender
    {
        public Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null) =>
            Task.FromResult(name);
    }

    private string FileOf(int bytes, string ext = ".pkg")
    {
        var path = Path.Combine(_dir, bytes + ext);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public async Task UpToTheLimit_Ps3Pulls()
    {
        var sender = new SizeRoutedSender(new Named("pull"), new Named("ftp"), maxPullBytes: 100);
        Assert.Equal("pull", await sender.SendAsync(FileOf(100), "/d/", new Progress<SendProgress>(), default));
    }

    [Fact]
    public async Task AboveTheLimit_GoesByFtp()
    {
        var sender = new SizeRoutedSender(new Named("pull"), new Named("ftp"), maxPullBytes: 100);
        Assert.Equal("ftp", await sender.SendAsync(FileOf(101), "/d/", new Progress<SendProgress>(), default));
    }

    [Theory]
    [InlineData(".p3t")]
    [InlineData(".iso")]
    [InlineData(".bin")]
    public async Task WhatIsNotAPackage_GoesByFtp_EvenSmall(string ext)
    {
        var sender = new SizeRoutedSender(new Named("pull"), new Named("ftp"), maxPullBytes: 100);
        Assert.Equal("ftp", await sender.SendAsync(FileOf(10, ext), "/d/", new Progress<SendProgress>(), default));
    }

    [Fact]
    public void ThereIsNoSizeLimit_TheConsolePulledFilesOverFourGib() => Assert.Equal(long.MaxValue, SizeRoutedSender.MaxPullBytes);
}
