using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EZLogin.Core.Updates;

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    Version CurrentVersion,
    Version? LatestVersion,
    string TagName,
    string ReleaseUrl,
    string? AssetName,
    string? AssetDownloadUrl,
    string ReleaseNotes,
    string? ErrorMessage = null);

public sealed class GitHubUpdateService
{
    public const string DefaultOwner = "NGR-Devs";
    public const string DefaultRepo = "EZLogin";

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EZLogin-Updater/1.0");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        Assembly? entry = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        Version? ver = entry.GetName().Version;
        if (ver is null)
        {
            return new Version(1, 0, 2);
        }

        return new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));
    }

    public static bool TryParseTagVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        string cleaned = tagName.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }

        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            cleaned = cleaned[..dashIdx];
        }

        if (!Version.TryParse(cleaned, out Version? parsed) || parsed is null)
        {
            return false;
        }

        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
        return true;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string owner = DefaultOwner,
        string repo = DefaultRepo,
        bool preferStandalone = false,
        CancellationToken cancellationToken = default)
    {
        Version current = GetCurrentVersion();
        string url = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using HttpResponseMessage response = await SharedHttpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false,
                    current,
                    null,
                    string.Empty,
                    $"https://github.com/{owner}/{repo}/releases",
                    null,
                    null,
                    string.Empty,
                    $"GitHub API returned HTTP {(int)response.StatusCode}.");
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseReleaseJson(json, current, preferStandalone);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false,
                current,
                null,
                string.Empty,
                $"https://github.com/{owner}/{repo}/releases",
                null,
                null,
                string.Empty,
                ex.Message);
        }
    }

    public static UpdateCheckResult ParseReleaseJson(
        string json,
        Version currentVersion,
        bool preferStandalone = true)
    {
        GitHubReleaseDto? dto = JsonSerializer.Deserialize<GitHubReleaseDto>(json);
        if (dto is null || !TryParseTagVersion(dto.TagName, out Version latest))
        {
            return new UpdateCheckResult(
                false,
                currentVersion,
                null,
                dto?.TagName ?? string.Empty,
                dto?.HtmlUrl ?? string.Empty,
                null,
                null,
                dto?.Body ?? string.Empty,
                "Could not parse release version.");
        }

        string preferredToken = preferStandalone ? "standalone" : "net8";
        GitHubAssetDto? asset = dto.Assets?.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name)
            && a.Name.Contains(preferredToken, StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            ?? dto.Assets?.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name)
                && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

        return new UpdateCheckResult(
            UpdateAvailable: latest > currentVersion,
            CurrentVersion: currentVersion,
            LatestVersion: latest,
            TagName: dto.TagName ?? string.Empty,
            ReleaseUrl: dto.HtmlUrl ?? $"https://github.com/{DefaultOwner}/{DefaultRepo}/releases",
            AssetName: asset?.Name,
            AssetDownloadUrl: asset?.BrowserDownloadUrl,
            ReleaseNotes: dto.Body ?? string.Empty);
    }

    public async Task<(bool Started, string? ErrorMessage)> DownloadAndApplyUpdateAsync(
        UpdateCheckResult update,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.AssetDownloadUrl))
        {
            return (false, "Release does not contain a downloadable ZIP asset.");
        }

        string? currentExePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
        {
            return (false, "Could not determine current executable path.");
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), $"EZLogin-update-{Guid.NewGuid():N}");
        string zipPath = Path.Combine(tempRoot, update.AssetName ?? "EZLogin-update.zip");
        string extractDir = Path.Combine(tempRoot, "extracted");

        try
        {
            Directory.CreateDirectory(tempRoot);
            progress?.Report($"Downloading {update.TagName}...");

            using (HttpResponseMessage response = await SharedHttpClient.GetAsync(
                update.AssetDownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken))
            {
                if (!response.IsSuccessStatusCode)
                {
                    return (false, $"Download failed (HTTP {(int)response.StatusCode}).");
                }

                await using Stream remote = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using FileStream local = File.Create(zipPath);
                await remote.CopyToAsync(local, cancellationToken);
            }

            progress?.Report("Extracting update...");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            string? newExePath = Directory
                .EnumerateFiles(extractDir, "*.exe", SearchOption.AllDirectories)
                .FirstOrDefault(static p => Path.GetFileName(p).Equals("EZLogin.exe", StringComparison.OrdinalIgnoreCase))
                ?? Directory.EnumerateFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();

            if (string.IsNullOrWhiteSpace(newExePath))
            {
                return (false, "Update archive does not contain EZLogin.exe.");
            }

            progress?.Report("Applying update and restarting...");
            int currentPid = Environment.ProcessId;
            string scriptPath = Path.Combine(tempRoot, "apply_update.cmd");
            string script =
                "@echo off\r\n" +
                "setlocal\r\n" +
                ":waitloop\r\n" +
                $"tasklist /FI \"PID eq {currentPid}\" 2>NUL | find /I \"{currentPid}\" >NUL\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  timeout /t 1 /nobreak >NUL\r\n" +
                "  goto waitloop\r\n" +
                ")\r\n" +
                $"copy /Y \"{newExePath}\" \"{currentExePath}\" >NUL\r\n" +
                $"start \"\" \"{currentExePath}\"\r\n" +
                $"rmdir /S /Q \"{tempRoot}\" >NUL 2>&1\r\n";

            await File.WriteAllTextAsync(scriptPath, script, Encoding.ASCII, cancellationToken);

            var startInfo = new ProcessStartInfo("cmd.exe", $"/C \"{scriptPath}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(currentExePath) ?? tempRoot
            };

            Process? launched = Process.Start(startInfo);
            if (launched is null)
            {
                return (false, "Could not launch update installer script.");
            }

            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }
}
