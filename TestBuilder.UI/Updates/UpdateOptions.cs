using System.Text.Json;

namespace TestBuilder.UI.Updates;

/// <summary>
/// Настройки проверки обновлений из GitHub Releases.
/// </summary>
public sealed class UpdateOptions
{
    /// <summary>Владелец GitHub-репозитория.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Имя GitHub-репозитория.</summary>
    public string Repository { get; set; } = string.Empty;

    /// <summary>Имя exe-ассета обновления.</summary>
    public string AssetName { get; set; } = "TestBuilder.UI.exe";

    /// <summary>Имя ассета с SHA256-контрольной суммой.</summary>
    public string ChecksumAssetName { get; set; } = "TestBuilder.UI.exe.sha256";

    /// <summary>Проверять обновления при запуске.</summary>
    public bool CheckOnStartup { get; set; } = true;

    /// <summary>Скачивать и устанавливать обновление без запроса пользователя.</summary>
    public bool AutoInstall { get; set; } = true;

    /// <summary>Токен GitHub (берётся из окружения, не из репозитория).</summary>
    public string? Token { get; set; }

    /// <summary>Признак заполнения обязательных полей.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Owner) &&
        !string.IsNullOrWhiteSpace(Repository) &&
        !Owner.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Загружает настройки из <c>update.json</c> рядом с приложением.
    /// </summary>
    public static UpdateOptions Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "update.json");
        UpdateOptions? options = null;
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path);
                options = JsonSerializer.Deserialize<UpdateOptions>(
                    json,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true,
                    });
            }
            catch (JsonException)
            {
                options = null;
            }
        }

        options ??= new UpdateOptions();
        options.Token = Environment.GetEnvironmentVariable("TESTBUILDER_GITHUB_TOKEN")
                        ?? Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        return options;
    }
}
