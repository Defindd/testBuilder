using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace TestBuilder.UI.Updates;

/// <summary>
/// Проверка GitHub Releases, скачивание и установка обновления standalone-приложения.
/// </summary>
public sealed class UpdateService
{
    private const string StagingFileName = "TestBuilder.UI.update.exe";

    private static readonly Regex HashRegex = new(
        @"\b[0-9a-fA-F]{64}\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly HttpClient _httpClient;
    private readonly ILogger _logger;
    private readonly Version _currentVersion;

    /// <summary>
    /// Создаёт сервис обновлений.
    /// </summary>
    public UpdateService(
        HttpClient? httpClient = null,
        ILogger? logger = null,
        Version? currentVersion = null)
    {
        _httpClient = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        _logger = logger ?? NullLogger.Instance;
        _currentVersion = NormalizeVersion(currentVersion ?? GetCurrentVersion());
    }

    /// <summary>Версия текущего приложения.</summary>
    public Version CurrentVersion => _currentVersion;

    private static Version NormalizeVersion(Version version)
    {
        return new Version(
            version.Major,
            version.Minor,
            Math.Max(version.Build, 0));
    }

    private static Version GetCurrentVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        var versionText = informational?.Split('+')[0];
        return Version.TryParse(versionText, out var version)
            ? version
            : assembly.GetName().Version ?? new Version(0, 0, 0);
    }

    /// <summary>
    /// Определяет, запущено ли приложение из каталога сборки <c>bin</c>.
    /// В этом режиме автообновление не выполняется.
    /// </summary>
    public static bool IsDevelopmentBuild()
    {
        return AppContext.BaseDirectory
            .Contains(
                $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Проверяет последний опубликованный release.
    /// </summary>
    public async Task<UpdateInfo?> CheckForUpdatesAsync(
        UpdateOptions options,
        CancellationToken ct)
    {
        if (!options.IsConfigured)
        {
            return null;
        }

        var url = $"https://api.github.com/repos/{options.Owner}/{options.Repository}/releases/latest";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddHeaders(request, options.Token, api: true);

        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden ||
            (int)response.StatusCode == 429)
        {
            _logger.LogWarning(
                "GitHub API вернул {Status}; пробую определить последний релиз через web-редирект.",
                (int)response.StatusCode);
            return await CheckViaWebAsync(options, ct).ConfigureAwait(false);
        }

        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = document.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement)
            ? tagElement.GetString() ?? string.Empty
            : string.Empty;
        var versionText = tag.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var parsedLatest))
        {
            _logger.LogWarning("Релиз '{Tag}' имеет нераспознаваемую версию.", tag);
            return null;
        }

        var latest = NormalizeVersion(parsedLatest);
        if (latest <= CurrentVersion)
        {
            return null;
        }

        var assetName = options.AssetName;
        var checksumName = options.ChecksumAssetName;
        string? downloadUrl = null;
        string? checksumUrl = null;
        long assetSize = 0;

        if (root.TryGetProperty("assets", out var assets) &&
            assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var assetNameValue = asset.TryGetProperty("name", out var assetNameElement)
                    ? assetNameElement.GetString()
                    : null;
                if (string.Equals(assetNameValue, assetName, StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset.TryGetProperty("browser_download_url", out var urlElement)
                        ? urlElement.GetString()
                        : null;
                    assetSize = asset.TryGetProperty("size", out var sizeElement) &&
                                sizeElement.TryGetInt64(out var size)
                        ? size
                        : 0;
                }
                else if (string.Equals(assetNameValue, checksumName, StringComparison.OrdinalIgnoreCase))
                {
                    checksumUrl = asset.TryGetProperty("browser_download_url", out var urlElement)
                        ? urlElement.GetString()
                        : null;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            _logger.LogWarning(
                "В релизе '{Tag}' не найден ассет '{Asset}'.",
                tag,
                assetName);
            return null;
        }

        return new UpdateInfo(
            latest,
            tag,
            root.TryGetProperty("name", out var nameElement) && !string.IsNullOrWhiteSpace(nameElement.GetString())
                ? nameElement.GetString()!
                : tag,
            root.TryGetProperty("body", out var bodyElement)
                ? bodyElement.GetString() ?? string.Empty
                : string.Empty,
            downloadUrl,
            checksumUrl,
            assetSize);
    }

    /// <summary>
    /// Резервная проверка последнего релиза без GitHub API (через web-редирект
    /// <c>/releases/latest</c>). Нужна при исчерпании анонимного rate limit.
    /// </summary>
    private async Task<UpdateInfo?> CheckViaWebAsync(UpdateOptions options, CancellationToken ct)
    {
        var url = $"https://github.com/{options.Owner}/{options.Repository}/releases/latest";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddHeaders(request, options.Token, api: false);
        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var finalUri = response.RequestMessage?.RequestUri;
        const string tagMarker = "/releases/tag/";
        var path = finalUri?.AbsolutePath ?? string.Empty;
        var index = path.IndexOf(tagMarker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        var tag = Uri.UnescapeDataString(
            path[(index + tagMarker.Length)..].Trim('/'));
        var versionText = tag.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var parsedLatest))
        {
            _logger.LogWarning("Релиз '{Tag}' имеет нераспознаваемую версию.", tag);
            return null;
        }

        var latest = NormalizeVersion(parsedLatest);
        if (latest <= CurrentVersion)
        {
            return null;
        }

        var releaseBase =
            $"https://github.com/{options.Owner}/{options.Repository}/releases/download/{Uri.EscapeDataString(tag)}/";
        var downloadUrl = releaseBase + Uri.EscapeDataString(options.AssetName);
        var checksumUrl = string.IsNullOrWhiteSpace(options.ChecksumAssetName)
            ? null
            : releaseBase + Uri.EscapeDataString(options.ChecksumAssetName);

        return new UpdateInfo(
            latest,
            tag,
            tag,
            string.Empty,
            downloadUrl,
            checksumUrl,
            0);
    }

    /// <summary>
    /// Скачивает, проверяет и запускает установку обновления.
    /// После успешного запуска установщика приложение должно завершиться.
    /// </summary>
    public async Task DownloadAndInstallAsync(
        UpdateInfo info,
        UpdateOptions options,
        IProgress<int>? progress,
        CancellationToken ct)
    {
        var currentExe = GetCurrentExe();
        var directory = Path.GetDirectoryName(currentExe)
                        ?? throw new InvalidOperationException("Не удалось определить каталог приложения.");
        EnsureWritable(directory);

        var target = Path.Combine(directory, StagingFileName);
        await DownloadFileAsync(
            info.DownloadUrl,
            target,
            info.AssetSize,
            options.Token,
            progress,
            ct).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(info.ChecksumUrl))
        {
            await VerifyChecksumAsync(info.ChecksumUrl, target, options.Token, ct)
                .ConfigureAwait(false);
        }
        else
        {
            _logger.LogWarning("У релиза нет ассета контрольной суммы; проверка SHA256 пропущена.");
        }

        StartInstaller(currentExe, target, info.Version);
    }

    private async Task DownloadFileAsync(
        string url,
        string target,
        long expectedSize,
        string? token,
        IProgress<int>? progress,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        AddHeaders(request, token, api: false);
        using var response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? expectedSize;
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var destination = File.Create(target);

        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            readTotal += read;
            if (total > 0)
            {
                progress?.Report((int)Math.Min(100, readTotal * 100 / total));
            }
        }

        progress?.Report(100);
    }

    private async Task VerifyChecksumAsync(
        string checksumUrl,
        string filePath,
        string? token,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, checksumUrl);
        AddHeaders(request, token, api: false);
        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var match = HashRegex.Match(text);
        if (!match.Success)
        {
            File.Delete(filePath);
            throw new InvalidOperationException("Не удалось прочитать SHA256 обновления.");
        }

        await using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, match.Value, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(filePath);
            throw new InvalidOperationException("SHA256 скачанного обновления не совпадает.");
        }
    }

    private void StartInstaller(string currentExe, string stagingPath, Version version)
    {
        var directory = Path.GetDirectoryName(currentExe)
                        ?? throw new InvalidOperationException("Не удалось определить каталог приложения.");
        var exeName = Path.GetFileName(currentExe);
        var batchPath = Path.Combine(directory, $"TestBuilder.update-{version}-{Guid.NewGuid():N}.cmd");
        var pid = Environment.ProcessId;

        if (!File.Exists(stagingPath))
        {
            throw new InvalidOperationException("Скачанный файл обновления не найден.");
        }

        var script = $"""
            @echo off
            setlocal
            set "DIR=%~dp0"
            :wait
            tasklist /FI "PID eq {pid}" 2>nul | find "{pid}" >nul
            if not errorlevel 1 (
              ping -n 2 127.0.0.1 >nul
              goto wait
            )
            copy /Y "%DIR%{StagingFileName}" "%DIR%{EscapeBatch(exeName)}" >nul
            if errorlevel 1 (
              echo Update failed: cannot replace {EscapeBatch(exeName)} > "%DIR%TestBuilder.update.log"
              goto restart
            )
            del "%DIR%{StagingFileName}" >nul 2>&1
            :restart
            if exist "%DIR%..\start-ui.cmd" (
              start "" "%DIR%..\start-ui.cmd"
            ) else if exist "%DIR%..\TestBuilder.exe" (
              start "" "%DIR%..\TestBuilder.exe"
            ) else if exist "%DIR%start-ui.cmd" (
              start "" "%DIR%start-ui.cmd"
            ) else (
              start "" "%DIR%{EscapeBatch(exeName)}"
            )
            del "%~f0" >nul 2>&1
            """;
        File.WriteAllText(batchPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var startInfo = new ProcessStartInfo("cmd.exe", $"/c \"{batchPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = directory,
        };
        Process.Start(startInfo);
    }

    private static string GetCurrentExe()
    {
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) ||
            !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(currentExe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Автообновление доступно только для standalone TestBuilder.UI.exe.");
        }

        return currentExe;
    }

    private static void EnsureWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".update-probe-{Guid.NewGuid():N}");
            using (File.Create(probe))
            {
            }

            File.Delete(probe);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Нет прав на запись в каталог приложения. Запустите обновление вручную из-под администратора или перенесите приложение в пользовательский каталог.",
                ex);
        }
    }

    private static string EscapeBatch(string value)
    {
        return value.Replace("%", "%%");
    }

    private static void AddHeaders(HttpRequestMessage request, string? token, bool api)
    {
        request.Headers.UserAgent.ParseAdd("TestBuilder-Updater/1.0");
        if (api)
        {
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
        }

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }
    }
}
