using PS3Kit.App.ViewModels;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;

namespace PS3Kit.App.Tests;

public sealed class FtpLoginTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-ftplogin-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void SavedPassword_IsNotReadableInTheFile_AndComesBack()
    {
        new AppConfig(ConfigPath).SaveFtpLogin(new FtpLogin("fulano", "segredo-de-teste"));

        var onDisk = File.ReadAllText(ConfigPath);
        Assert.DoesNotContain("segredo-de-teste", onDisk);
        Assert.Contains("fulano", onDisk);
        Assert.Equal(new FtpLogin("fulano", "segredo-de-teste"), new AppConfig(ConfigPath).LoadFtpLogin());
    }

    [Fact]
    public void SavingTheAddress_KeepsTheLogin_AndTheOtherWayRound()
    {
        var config = new AppConfig(ConfigPath);
        config.SaveLastIp("192.168.0.50");
        config.SaveFtpLogin(new FtpLogin("fulano", "x"));
        config.SaveLastIp("192.168.0.51");

        Assert.Equal("192.168.0.51", config.LoadLastIp());
        Assert.Equal("fulano", config.LoadFtpLogin()?.User);
    }

    [Fact]
    public void PasswordThatCannotBeOpened_IsNoLogin_NotACrash()
    {
        new AppConfig(ConfigPath).SaveFtpLogin(new FtpLogin("fulano", "x"));
        var other = new AppConfig(ConfigPath, unprotect: _ => throw new System.Security.Cryptography.CryptographicException("outra conta"));

        Assert.Null(other.LoadFtpLogin());
    }

    [Fact]
    public void Forget_RemovesUserAndPassword()
    {
        var config = new AppConfig(ConfigPath);
        config.SaveFtpLogin(new FtpLogin("fulano", "x"));
        config.SaveFtpLogin(null);

        Assert.Null(config.LoadFtpLogin());
        Assert.DoesNotContain("fulano", File.ReadAllText(ConfigPath));
    }

    [Fact]
    public async Task Connect_SavesWhatWasTyped_EmptyPasswordKeepsTheSavedOne_EmptyUserForgets()
    {
        var config = new AppConfig(ConfigPath);
        var vm = new ConnectViewModel(new FakeNetwork(), config, new FakeDialogs()) { Ip = "192.168.0.50", FtpUser = "fulano", FtpPassword = "um" };
        await vm.ConnectCommand.ExecuteAsync(null);
        Assert.Equal(new FtpLogin("fulano", "um"), config.LoadFtpLogin());

        var again = new ConnectViewModel(new FakeNetwork(), config, new FakeDialogs()) { Ip = "192.168.0.50" };
        Assert.Equal("fulano", again.FtpUser);
        Assert.True(again.HasSavedFtpLogin);
        await again.ConnectCommand.ExecuteAsync(null);
        Assert.Equal(new FtpLogin("fulano", "um"), config.LoadFtpLogin());

        again.FtpUser = "";
        await again.ConnectCommand.ExecuteAsync(null);
        Assert.Null(config.LoadFtpLogin());
    }

    [Fact]
    public void RefusedLogin_HasItsOwnFailureKind_AndIsNotRetriedAsANetworkError()
    {
        var e = new FtpLoginException(new InvalidOperationException("530"));
        Assert.Equal(FailureKind.FtpLogin, PartFailure.KindOf(e));
        Assert.False(typeof(IOException).IsAssignableFrom(typeof(FtpLoginException)));
        Assert.Contains("FTP com senha", FailureTexts.For(new PartFailure(FailureKind.FtpLogin, e)));
    }
}
