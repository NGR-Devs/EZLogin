using System.Text;
using System.Text.Json;

namespace EZLogin.Core.Configuration;

public static class ConfigManager
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string GetDefaultConfigFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = AppContext.BaseDirectory;
        }

        return Path.Combine(localAppData, "EZLogin", "config.json");
    }

    public static AppConfig Load(string filePath, string? defaultJson = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return LoadFromJson(defaultJson);
        }

        try
        {
            string json = File.ReadAllText(filePath, Encoding.UTF8);
            return LoadFromJson(json);
        }
        catch
        {
            return LoadFromJson(defaultJson);
        }
    }

    public static AppConfig LoadFromJson(string? json)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                AppConfig config = JsonSerializer.Deserialize<AppConfig>(json, SerializerOptions) ?? new AppConfig();
                config.Normalize();
                return config;
            }
            catch
            {
                // Fall through to built-in defaults.
            }
        }

        var fallback = new AppConfig();
        fallback.Normalize();
        return fallback;
    }

    public static void Save(string filePath, AppConfig config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(config);

        config.Normalize();

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(config, SerializerOptions);
        string tmpPath = filePath + ".tmp";
        File.WriteAllText(tmpPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmpPath, filePath, overwrite: true);
    }
}
