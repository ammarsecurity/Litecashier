using System.Security.Cryptography;
using System.Text;

namespace RestaurantPOS.Services.OnlineSync;

/// <summary>Sync keys, hashes and image file names shared by the client and the server.</summary>
public static class OnlineSyncCrypto
{
    public const string KeyPrefix = "lrs_";

    /// <summary>Prefix of image files the cloud stores for synced menus (content-addressed).</summary>
    public const string ImageFilePrefix = "os-";

    private static readonly HashSet<string> AllowedImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { "jpg", "jpeg", "png", "webp", "gif" };

    public static string GenerateKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return KeyPrefix + token;
    }

    public static string HashKey(string key) => Sha256Hex(Encoding.UTF8.GetBytes(key.Trim()));

    public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static async Task<string> Sha256HexAsync(Stream stream, CancellationToken cancellationToken)
    {
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool IsValidHash(string? hash) =>
        hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Normalized extension (no dot, lowercase) when allowed; otherwise null.</summary>
    public static string? NormalizeImageExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return null;
        var ext = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (ext == "jpeg") ext = "jpg";
        return AllowedImageExtensions.Contains(ext) ? ext : null;
    }

    public static string ImageFileName(string hash, string extension) => $"{ImageFilePrefix}{hash}.{extension}";

    public static string ImagesDirectory() => Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "Images");

    public static string MaskKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (key.Length <= 10) return new string('•', key.Length);
        return key[..8] + new string('•', 8) + key[^4..];
    }

    /// <summary>Image format from the file's leading bytes (jpg, png, gif, webp), or null.</summary>
    public static string? DetectImageExtension(ReadOnlySpan<byte> head)
    {
        foreach (var ext in new[] { "jpg", "png", "gif", "webp" })
        {
            if (LooksLikeImage(head, ext)) return ext;
        }

        return null;
    }

    /// <summary>
    /// Checks the leading bytes match a real image format for the declared extension.
    /// </summary>
    public static bool LooksLikeImage(ReadOnlySpan<byte> head, string extension)
    {
        return extension switch
        {
            "jpg" => head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF,
            "png" => head.Length >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47,
            "gif" => head.Length >= 6 && head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46,
            "webp" => head.Length >= 12 && head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46
                      && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50,
            _ => false,
        };
    }
}
