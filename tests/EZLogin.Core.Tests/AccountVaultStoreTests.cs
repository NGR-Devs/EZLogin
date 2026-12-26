using EZLogin.Core.Configuration;
using EZLogin.Core.Models;

namespace EZLogin.Core.Tests;

public sealed class AccountVaultStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsEncryptedAccountsWithoutPlaintextOnDisk()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"ezlogin-vault-{Guid.NewGuid():N}.dat");
        try
        {
            var accounts = new List<AccountEntry>
            {
                new() { Id = "1", Username = "SuperSecretUser", Password = "UltraSecretPassword!99", Nickname = "MainBard" },
                new() { Id = "2", Username = "SecondHero", Password = "Another#PassWord42" }
            };

            Assert.True(AccountVaultStore.SaveAccounts(accounts, tempPath));
            Assert.True(File.Exists(tempPath));

            string diskContent = File.ReadAllText(tempPath);
            Assert.DoesNotContain("SuperSecretUser", diskContent, StringComparison.Ordinal);
            Assert.DoesNotContain("UltraSecretPassword!99", diskContent, StringComparison.Ordinal);
            Assert.DoesNotContain("SecondHero", diskContent, StringComparison.Ordinal);
            Assert.DoesNotContain("MainBard", diskContent, StringComparison.Ordinal);

            bool ok = AccountVaultStore.TryLoadAccounts(out List<AccountEntry> loaded, tempPath);
            Assert.True(ok);
            Assert.Equal(2, loaded.Count);
            Assert.Equal("SuperSecretUser", loaded[0].Username);
            Assert.Equal("UltraSecretPassword!99", loaded[0].Password);
            Assert.Equal("MainBard", loaded[0].Nickname);
            Assert.Equal("SecondHero", loaded[1].Username);
            Assert.Equal("Another#PassWord42", loaded[1].Password);
            Assert.Equal(string.Empty, loaded[1].Nickname);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void TryLoadAccounts_TamperedCiphertext_ReturnsFalse()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"ezlogin-vault-{Guid.NewGuid():N}.dat");
        try
        {
            _ = AccountVaultStore.SaveAccounts([new AccountEntry { Id = "1", Username = "u", Password = "p" }], tempPath);
            string json = File.ReadAllText(tempPath);
            // Flip a character inside CipherBase64 or TagBase64
            string tampered = json.Replace("==", "AB");
            if (tampered == json)
            {
                tampered = json.Replace("\"Version\": 1", "\"Version\": 1").Replace("TagBase64\": \"", "TagBase64\": \"A");
            }

            File.WriteAllText(tempPath, tampered);

            Assert.False(AccountVaultStore.TryLoadAccounts(out List<AccountEntry> loaded, tempPath));
            Assert.Empty(loaded);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
