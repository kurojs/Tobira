using Windows.Security.Credentials;

namespace Tobira.Services;

/// <summary>One API key per online service, kept in Windows Credential Manager.</summary>
public static class CloudKey
{
    private const string Resource = "Tobira.Transcription";

    /// <summary>A key was saved or removed.</summary>
    public static event Action? Changed;

    public static string? Get(string provider)
    {
        try
        {
            var credential = new PasswordVault().Retrieve(Resource, provider);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch (Exception)
        {
            // PasswordVault throws when the entry does not exist.
            return null;
        }
    }

    public static void Set(string provider, string key)
    {
        Delete(provider);
        new PasswordVault().Add(new PasswordCredential(Resource, provider, key));
        Changed?.Invoke();
    }

    public static void Remove(string provider)
    {
        Delete(provider);
        Changed?.Invoke();
    }

    private static void Delete(string provider)
    {
        try
        {
            var vault = new PasswordVault();
            vault.Remove(vault.Retrieve(Resource, provider));
        }
        catch (Exception)
        {
            // Nothing saved.
        }
    }
}
