using EZLogin.Core.Configuration;

namespace EZLogin.Core.Tests;

public sealed class ConfigManagerTests
{
    [Fact]
    public void Load_MissingFile_ReturnsNormalizedDefaults()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"ezlogin-missing-{Guid.NewGuid():N}.json");
        AppConfig cfg = ConfigManager.Load(missing);

        Assert.True(cfg.AutoFocusGame);
        Assert.NotEmpty(cfg.GameWindowTitleKeywords);
        Assert.NotEmpty(cfg.GameProcessNames);
        Assert.InRange(cfg.TypingDelayMs, 5, 150);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAndClampsValues()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ezlogin-cfg-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new AppConfig
            {
                AutoFocusGame = false,
                TypingDelayMs = 999,
                PostSubmitVerifyMs = 10,
                FieldDetectTimeoutMs = 999999,
                WindowLeft = 100.5,
                WindowTop = 200.25
            };

            ConfigManager.Save(path, cfg);
            AppConfig loaded = ConfigManager.Load(path);

            Assert.False(loaded.AutoFocusGame);
            Assert.Equal(150, loaded.TypingDelayMs);
            Assert.Equal(1000, loaded.PostSubmitVerifyMs);
            Assert.Equal(30000, loaded.FieldDetectTimeoutMs);
            Assert.Equal(100.5, loaded.WindowLeft);
            Assert.Equal(200.25, loaded.WindowTop);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
