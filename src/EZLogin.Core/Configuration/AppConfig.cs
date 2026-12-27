namespace EZLogin.Core.Configuration;

public sealed class AppConfig
{
    public bool AutoFocusGame { get; set; } = true;

    public bool UseTabToSwitchFields { get; set; } = true;

    public bool UseConnectButtonToSubmit { get; set; }

    public string GameLauncherPath { get; set; } = string.Empty;

    public List<string> GameWindowTitleKeywords { get; set; } = ["Origin Online", "Silkroad", "SRO_Client"];

    public List<string> GameProcessNames { get; set; } = ["sro_client", "Origin", "OriginOnline"];

    public int TypingDelayMs { get; set; } = 18;

    public int PostSubmitVerifyMs { get; set; } = 12000;

    public int FieldDetectTimeoutMs { get; set; } = 3000;

    public double? WindowLeft { get; set; }

    public double? WindowTop { get; set; }

    public void Normalize()
    {
        TypingDelayMs = Math.Clamp(TypingDelayMs, 5, 150);
        PostSubmitVerifyMs = Math.Clamp(PostSubmitVerifyMs, 1000, 30000);
        FieldDetectTimeoutMs = Math.Clamp(FieldDetectTimeoutMs, 500, 30000);

        if (GameWindowTitleKeywords is null || GameWindowTitleKeywords.Count == 0)
        {
            GameWindowTitleKeywords = ["Origin Online", "Silkroad", "SRO_Client"];
        }
        else
        {
            GameWindowTitleKeywords = GameWindowTitleKeywords
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (GameProcessNames is null || GameProcessNames.Count == 0)
        {
            GameProcessNames = ["sro_client", "Origin", "OriginOnline"];
        }
        else
        {
            GameProcessNames = GameProcessNames
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(static s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
