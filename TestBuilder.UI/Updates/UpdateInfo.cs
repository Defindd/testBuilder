namespace TestBuilder.UI.Updates;

/// <summary>
/// Информация о доступном GitHub Release.
/// </summary>
public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string ReleaseName,
    string Notes,
    string DownloadUrl,
    string? ChecksumUrl,
    long AssetSize);
