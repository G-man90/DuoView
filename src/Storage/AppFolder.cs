using System.Security.Cryptography;

namespace DuoView.Storage;

/// <summary>DuoView's own folder for this Windows user. Secrets in it are encrypted for that user.</summary>
internal static class AppFolder
{
    private static readonly string Root = Directory.CreateDirectory(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuoView")).FullName;

    public static string PathOf(string name) => Path.Combine(Root, name);

    /// <summary>Returns null if the secret is missing or cannot be opened by this user.</summary>
    public static byte[]? ReadSecret(string name)
    {
        try
        {
            return ProtectedData.Unprotect(File.ReadAllBytes(PathOf(name)), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Replaces the file in one step, so a crash cannot leave half of it.</summary>
    public static void WriteSecret(string name, byte[] secret)
    {
        var temporary = PathOf(name + ".new");
        File.WriteAllBytes(temporary, ProtectedData.Protect(secret, null, DataProtectionScope.CurrentUser));
        File.Move(temporary, PathOf(name), overwrite: true);
    }
}
