using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PS3Kit.App;

/// <summary>User and password of the PS3's FTP, when the person set one in webMAN.</summary>
public sealed record FtpLogin(string User, string Password);

/// <summary>A console the program has connected to. <paramref name="Id"/> is the scrambled identifier, never the network card's address.</summary>
public sealed record SavedConsole(string Id, string Name, string Ip);

/// <summary>The settings kept between runs. Reading or writing them never throws: a missing or broken file is just "nothing saved".</summary>
/// <param name="protect">Ciphers the FTP password before it goes to disk; the default is Windows data protection, tied to the user's account.</param>
/// <param name="unprotect">The reverse of <paramref name="protect"/>.</param>
public sealed class AppConfig(string path, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null)
{
    private sealed record Data(string? LastIp, string? FtpUser = null, string? FtpPassword = null, bool? CheckWebManVersion = null,
        List<SavedConsole>? Consoles = null, string? Language = null, bool? CheckOwnVersion = null, string? NetworkCard = null);

    private readonly Func<byte[], byte[]> _protect = protect ?? (b => ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser));
    private readonly Func<byte[], byte[]> _unprotect = unprotect ?? (b => ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser));

    /// <summary>Whether the program may ask the author's page for the newest webMAN. On until turned off.</summary>
    public bool CheckWebManVersion
    {
        get => Load()?.CheckWebManVersion ?? true;
        set => Save((Load() ?? new Data(null)) with { CheckWebManVersion = value });
    }

    /// <summary>Whether the program may look, when it opens, for a newer PS3 Kit. On until turned off.</summary>
    public bool CheckOwnVersion
    {
        get => Load()?.CheckOwnVersion ?? true;
        set => Save((Load() ?? new Data(null)) with { CheckOwnVersion = value });
    }

    /// <summary>The id of the network card chosen to talk to the PS3; null = automatic.</summary>
    public string? NetworkCard
    {
        get => Load()?.NetworkCard;
        set => Save((Load() ?? new Data(null)) with { NetworkCard = value });
    }

    public const int MaxConsoles = 20;
    public const int MaxNameLength = 40;

    public IReadOnlyList<SavedConsole> LoadConsoles() =>
        (Load()?.Consoles ?? []).Where(c => c is { Id.Length: > 0, Ip.Length: > 0 }).ToList();

    /// <summary>Keeps the console's latest address; a new console gets the name "PS3 n". The name the person gave is kept.</summary>
    public void RememberConsole(string id, string ip)
    {
        var data = Load() ?? new Data(null);
        var list = (data.Consoles ?? []).Where(c => c is { Id.Length: > 0 }).ToList();
        var i = list.FindIndex(c => c.Id == id);
        if (i >= 0) list[i] = list[i] with { Ip = ip };
        else
        {
            var n = 1;
            while (list.Any(c => c.Name == "PS3 " + n)) n++;
            list.Add(new SavedConsole(id, "PS3 " + n, ip));
            if (list.Count > MaxConsoles) list.RemoveAt(0);
        }
        Save(data with { Consoles = list });
    }

    public void RenameConsole(string id, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        var data = Load();
        if (data?.Consoles is null) return;
        Save(data with { Consoles = data.Consoles.Select(c => c.Id == id ? c with { Name = name } : c).ToList() });
    }

    /// <summary>Takes the console off the list. The record of what was sent to it is kept (it is what authorises deleting there).</summary>
    public void ForgetConsole(string id)
    {
        var data = Load();
        if (data?.Consoles is null) return;
        Save(data with { Consoles = data.Consoles.Where(c => c.Id != id).ToList() });
    }

    /// <summary>"pt", "en", "es", or null to follow Windows.</summary>
    public string? LoadLanguage() => Load()?.Language;

    public void SaveLanguage(string language) => Save((Load() ?? new Data(null)) with { Language = language });

    public string? LoadLastIp() => Load()?.LastIp;

    public void SaveLastIp(string ip) => Save((Load() ?? new Data(null)) with { LastIp = ip });

    /// <summary>The saved FTP login; null when there is none or the password cannot be opened (another Windows account, another PC).</summary>
    public FtpLogin? LoadFtpLogin()
    {
        var data = Load();
        if (string.IsNullOrEmpty(data?.FtpUser)) return null;
        try
        {
            var password = string.IsNullOrEmpty(data.FtpPassword) ? "" : Encoding.UTF8.GetString(_unprotect(Convert.FromBase64String(data.FtpPassword)));
            return new FtpLogin(data.FtpUser, password);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The user name alone, to show on the screen without opening the password.</summary>
    public string? LoadFtpUser() => Load()?.FtpUser;

    /// <summary>Saves the login (the password ciphered), or forgets it when <paramref name="login"/> is null.</summary>
    public void SaveFtpLogin(FtpLogin? login)
    {
        var data = Load() ?? new Data(null);
        try
        {
            Save(login is null
                ? data with { FtpUser = null, FtpPassword = null }
                : data with { FtpUser = login.User, FtpPassword = Convert.ToBase64String(_protect(Encoding.UTF8.GetBytes(login.Password))) });
        }
        catch (CryptographicException)
        {
            // The password could not be ciphered: it is not saved in the clear. The person types it again next time.
        }
    }

    // The file exists but could not be read just now (in use, no access). Saving then would replace everything that is
    // in it (consoles, login, language) with the one field being saved, so nothing is written until it reads again.
    private bool _unreadable;

    private Data? Load()
    {
        _unreadable = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) : null;
            }
            catch (JsonException)
            {
                return null;   // damaged for good: starting again is all there is
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < 3) { Thread.Sleep(80); continue; }
                _unreadable = true;
                return null;
            }
        }
    }

    private void Save(Data data)
    {
        try
        {
            if (_unreadable) return;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(dir);
            // Whole or not at all: a crash in the middle must not leave half a file.
            var tmp = Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tmp, JsonSerializer.Serialize(data));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: the user types it again next time.
        }
    }
}
