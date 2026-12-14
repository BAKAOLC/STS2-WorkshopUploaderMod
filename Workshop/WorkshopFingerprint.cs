using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopFingerprint
{
    private static readonly ConcurrentDictionary<string, CachedFileHash> FileHashCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static string Text(string? value)
    {
        return Bytes(Encoding.UTF8.GetBytes(value ?? string.Empty));
    }

    public static string File(string path)
    {
        return TryGetFileHash(path, out var entry) ? entry.HashHex : string.Empty;
    }

    public static byte[] FileHashBytes(string path)
    {
        return TryGetFileHash(path, out var entry) ? entry.HashBytes : [];
    }

    public static string ContentManifest(IEnumerable<ContentPackageFile> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase))
        {
            Add(hash, file.Path);
            Add(hash, file.Hash);
            Add(hash, file.Size.ToString());
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static bool TryGetFileHash(string path, out CachedFileHash entry)
    {
        entry = default;
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            return false;

        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
            return false;

        var length = info.Length;
        var ticks = info.LastWriteTimeUtc.Ticks;
        if (FileHashCache.TryGetValue(fullPath, out var cached) &&
            cached.Length == length &&
            cached.LastWriteTicksUtc == ticks)
        {
            entry = cached;
            return true;
        }

        using var stream = System.IO.File.OpenRead(fullPath);
        var hashBytes = SHA256.HashData(stream);
        var hashHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        entry = new CachedFileHash(length, ticks, hashBytes, hashHex);
        FileHashCache[fullPath] = entry;
        return true;
    }

    private static string Bytes(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static void Add(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(bytes);
        hash.AppendData([0]);
    }

    private readonly record struct CachedFileHash(
        long Length,
        long LastWriteTicksUtc,
        byte[] HashBytes,
        string HashHex);
}