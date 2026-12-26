using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EZLogin.Core.Models;

namespace EZLogin.Core.Configuration;

public static class AccountVaultStore
{
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Pbkdf2Iterations = 210_000;

    private static readonly byte[] MagicHeader = "EZLOG1"u8.ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class EncryptedVaultEnvelope
    {
        public int Version { get; set; } = 1;
        public int Iterations { get; set; } = Pbkdf2Iterations;
        public string SaltBase64 { get; set; } = string.Empty;
        public string NonceBase64 { get; set; } = string.Empty;
        public string TagBase64 { get; set; } = string.Empty;
        public string CipherBase64 { get; set; } = string.Empty;
    }

    public static string GetDefaultVaultFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = AppContext.BaseDirectory;
        }

        return Path.Combine(localAppData, "EZLogin", "accounts.dat");
    }

    public static bool SaveAccounts(IReadOnlyList<AccountEntry> accounts, string? filePath = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);

        string path = filePath ?? GetDefaultVaultFilePath();
        string secret = BuildLocalMachineSecret();
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] key = DeriveKey(secret, salt, Pbkdf2Iterations);
        byte[] plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(accounts, JsonOptions));
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];

        try
        {
            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag, MagicHeader);
            }

            var envelope = new EncryptedVaultEnvelope
            {
                Version = 1,
                Iterations = Pbkdf2Iterations,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                CipherBase64 = Convert.ToBase64String(ciphertext)
            };

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(envelope, JsonOptions);
            string tmpPath = path + ".tmp";
            File.WriteAllText(tmpPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpPath, path, overwrite: true);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static List<AccountEntry> LoadAccounts(string? filePath = null)
    {
        return TryLoadAccounts(out List<AccountEntry> accounts, filePath) ? accounts : [];
    }

    public static bool TryLoadAccounts(out List<AccountEntry> accounts, string? filePath = null)
    {
        accounts = [];
        string path = filePath ?? GetDefaultVaultFilePath();
        if (!File.Exists(path))
        {
            return false;
        }

        byte[]? key = null;
        byte[]? plaintext = null;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            EncryptedVaultEnvelope? envelope = JsonSerializer.Deserialize<EncryptedVaultEnvelope>(json, JsonOptions);
            if (envelope is null
                || envelope.Version != 1
                || envelope.Iterations < 10_000
                || string.IsNullOrWhiteSpace(envelope.SaltBase64)
                || string.IsNullOrWhiteSpace(envelope.NonceBase64)
                || string.IsNullOrWhiteSpace(envelope.TagBase64)
                || string.IsNullOrWhiteSpace(envelope.CipherBase64))
            {
                return false;
            }

            byte[] salt = Convert.FromBase64String(envelope.SaltBase64);
            byte[] nonce = Convert.FromBase64String(envelope.NonceBase64);
            byte[] tag = Convert.FromBase64String(envelope.TagBase64);
            byte[] ciphertext = Convert.FromBase64String(envelope.CipherBase64);
            if (salt.Length != SaltSize || nonce.Length != NonceSize || tag.Length != TagSize)
            {
                return false;
            }

            key = DeriveKey(BuildLocalMachineSecret(), salt, envelope.Iterations);
            plaintext = new byte[ciphertext.Length];

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Decrypt(nonce, ciphertext, tag, plaintext, MagicHeader);
            }

            string decryptedJson = Encoding.UTF8.GetString(plaintext);
            List<AccountEntry>? loaded = JsonSerializer.Deserialize<List<AccountEntry>>(decryptedJson, JsonOptions);
            if (loaded is null)
            {
                return false;
            }

            foreach (AccountEntry entry in loaded)
            {
                if (string.IsNullOrWhiteSpace(entry.Id))
                {
                    entry.Id = Guid.NewGuid().ToString("N");
                }

                entry.Username ??= string.Empty;
                entry.Password ??= string.Empty;
                entry.Nickname ??= string.Empty;
            }

            accounts = loaded;
            return true;
        }
        catch
        {
            accounts = [];
            return false;
        }
        finally
        {
            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }

            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private static string BuildLocalMachineSecret()
    {
        string user = Environment.UserName ?? "user";
        string machine = Environment.MachineName ?? "local";
        return $"EZLOGIN-VAULT-V1::{machine}::{user}::NGR-Devs/EZLogin";
    }

    private static byte[] DeriveKey(string secret, byte[] salt, int iterations)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(secret),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            KeySize);
    }
}
