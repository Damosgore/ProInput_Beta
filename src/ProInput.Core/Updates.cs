using System.Text.Json;
namespace ProInput;

/// <summary>A published version newer than this one. Sha256 is the fingerprint GitHub computed when the installer was put online.</summary>
public sealed record UpdateInfo(string Version, string InstallerName, string InstallerUrl, long Size, string Sha256, string Page);

/// <summary>Reads the list of published versions. No download, no installation here (see Updater).</summary>
public static class UpdateFeed
{
    const string Repository = "Damosgore/ProInput_Beta";
    public const string Feed = "https://api.github.com/repos/" + Repository + "/releases?per_page=20";
    /// <summary>Page of the newest published version, opened when the update cannot be installed from here (GitHub redirects "latest" to it).</summary>
    public const string Releases = "https://github.com/Damosgore/ProInput_Beta/releases/latest";
    const string Downloads = "https://github.com/" + Repository + "/releases/download/", Pages = "https://github.com/" + Repository + "/releases/";
    const long MaxSize = 500_000_000;

    /// <summary>"v0.14.0" → 0.14.0; what follows a dash is left out. Null when it is not a version number.</summary>
    public static Version? Number(string text)
    {
        var s = text.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)) : null;
    }

    /// <summary>A build with a suffix (0.14.0-test1) is not one of the published versions: the published installer would replace it with something else,
    /// so a new version is only announced, never installed over it.</summary>
    public static bool CanInstallOver(string current) => !current.Contains('-');

    /// <summary>The newest published version above <paramref name="current"/> that has a usable installer, or null. Drafts, pre-releases and versions with a suffix are not offered.
    /// Throws when the answer is not a list of releases.</summary>
    public static UpdateInfo? Newest(string json, string current)
    {
        var mine = Number(current) ?? throw new ArgumentException("Bad version number: " + current);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Unexpected answer from GitHub");
        UpdateInfo? best = null; var top = mine;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Flag(r, "draft") || Flag(r, "prerelease")) continue;
            string tag = Text(r, "tag_name"); if (tag.Contains('-') || Number(tag) is not { } v || v <= top) continue;
            if (Installer(r, tag.TrimStart('v', 'V')) is not { } info) continue;
            best = info; top = v;
        }
        return best;
    }

    static UpdateInfo? Installer(JsonElement release, string version)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        string name = $"ProInput-Setup-{version}.exe";
        foreach (var a in assets.EnumerateArray())
        {
            if (Text(a, "name") != name) continue;
            string url = Text(a, "browser_download_url"), digest = Text(a, "digest"); const string Kind = "sha256:";
            long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
            // only this repository's own files, with a fingerprint to compare the download with
            if (!url.StartsWith(Downloads, StringComparison.Ordinal) || size <= 0 || size > MaxSize || !digest.StartsWith(Kind, StringComparison.OrdinalIgnoreCase)) return null;
            string sha = digest[Kind.Length..].ToLowerInvariant(); if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigitLower)) return null;
            string page = Text(release, "html_url"); if (!page.StartsWith(Pages, StringComparison.Ordinal)) page = Releases;
            return new(version, name, url, size, sha, page);
        }
        return null;
    }

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
