using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace STS2WorkshopUploader.Workshop;

/// <summary>
/// Computes the content key used by MegaCrit's Workshop review service.
/// Matches megacrit/sts2-mod-uploader's ContentKey algorithm byte-for-byte:
/// SHA-256 over one record per file sorted by UTF-8 bytes of the forward-slash relative path,
/// where each record is: big-endian uint64(pathByteLength), pathBytes, big-endian uint64(fileLength), fileSha256.
/// </summary>
internal static class WorkshopReviewContentKey
{
    private static readonly ConcurrentDictionary<string, CachedDirectoryContentKey> DirectoryKeyCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool IsValidKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        return trimmed.Length == 64 &&
               trimmed.All(static ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    public static string? NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return IsValidKey(trimmed) ? trimmed : null;
    }

    public static ContentKeyComputeResult FromDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return ContentKeyComputeResult.Empty;

        return FromDirectory(new DirectoryInfo(directoryPath));
    }

    public static ContentKeyComputeResult FromDirectory(DirectoryInfo content)
    {
        if (!content.Exists)
            return ContentKeyComputeResult.Empty;

        List<(byte[] Path, FileInfo File)> files = [];
        foreach (var entry in content.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (IsSymlinkOrReparsePoint(entry))
                return ContentKeyComputeResult.SymlinkDetected;

            if (entry is FileInfo file)
            {
                var relative = Path.GetRelativePath(content.FullName, file.FullName)
                    .Replace(Path.DirectorySeparatorChar, '/')
                    .Replace('\\', '/');
                files.Add((Encoding.UTF8.GetBytes(relative), file));
            }
        }

        if (files.Count == 0)
            return ContentKeyComputeResult.Empty;

        var cacheKey = $"dir:{content.FullName}";
        return ComputeHashCached(cacheKey, files);
    }

    public static ContentKeyComputeResult FromIncludedFiles(LocalModInfo mod, WorkshopMetadata metadata)
    {
        return FromIncludedFiles(mod.Path, metadata.Exclude);
    }

    public static ContentKeyComputeResult FromIncludedFiles(string modPath, IReadOnlyList<string> configuredExcludes)
    {
        if (string.IsNullOrWhiteSpace(modPath) || !Directory.Exists(modPath))
            return ContentKeyComputeResult.Empty;

        var root = new DirectoryInfo(modPath);
        List<(byte[] Path, FileInfo File)> files = [];
        var pendingDirectories = new Stack<DirectoryInfo>();
        pendingDirectories.Push(root);

        while (pendingDirectories.Count > 0)
        {
            var current = pendingDirectories.Pop();
            foreach (var entry in current.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                switch (entry)
                {
                    case DirectoryInfo subDir:
                        if (StagingBuilder.ShouldExcludeDirectory(root.FullName, subDir.FullName, configuredExcludes))
                            continue;
                        if (IsSymlinkOrReparsePoint(subDir))
                            return ContentKeyComputeResult.SymlinkDetected;
                        pendingDirectories.Push(subDir);
                        break;

                    case FileInfo file:
                        if (StagingBuilder.ShouldExclude(root.FullName, file.FullName, configuredExcludes))
                            continue;
                        if (IsSymlinkOrReparsePoint(file))
                            return ContentKeyComputeResult.SymlinkDetected;
                        var relative = Path.GetRelativePath(root.FullName, file.FullName)
                            .Replace(Path.DirectorySeparatorChar, '/')
                            .Replace('\\', '/');
                        files.Add((Encoding.UTF8.GetBytes(relative), file));
                        break;
                }
            }
        }

        if (files.Count == 0)
            return ContentKeyComputeResult.Empty;

        var excludeKey = string.Join('\0',
            configuredExcludes
                .Where(static pattern => !string.IsNullOrWhiteSpace(pattern))
                .Select(static pattern => pattern.Trim())
                .Order(StringComparer.OrdinalIgnoreCase));
        var cacheKey = $"inc:{root.FullName}|{excludeKey}";
        return ComputeHashCached(cacheKey, files);
    }

    private static bool IsSymlinkOrReparsePoint(FileSystemInfo entry)
    {
        return entry.LinkTarget != null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static ContentKeyComputeResult ComputeHashCached(string cacheKey, List<(byte[] Path, FileInfo File)> files)
    {
        files.Sort(static (a, b) => a.Path.AsSpan().SequenceCompareTo(b.Path));

        var statSignature = ComputeStatSignature(files);
        if (DirectoryKeyCache.TryGetValue(cacheKey, out var cached) &&
            string.Equals(cached.StatSignature, statSignature, StringComparison.Ordinal))
            return cached.Result;

        var result = ContentKeyComputeResult.Success(ComputeHashSorted(files));
        DirectoryKeyCache[cacheKey] = new CachedDirectoryContentKey(statSignature, result);
        return result;
    }

    private static string ComputeStatSignature(List<(byte[] Path, FileInfo File)> sortedFiles)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> numbers = stackalloc byte[24];
        foreach (var (path, file) in sortedFiles)
        {
            BinaryPrimitives.WriteInt64LittleEndian(numbers[..8], path.Length);
            BinaryPrimitives.WriteInt64LittleEndian(numbers[8..16], file.Length);
            BinaryPrimitives.WriteInt64LittleEndian(numbers[16..24], file.LastWriteTimeUtc.Ticks);
            hash.AppendData(numbers);
            hash.AppendData(path);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string ComputeHashSorted(List<(byte[] Path, FileInfo File)> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> number = stackalloc byte[8];

        foreach (var (path, file) in files)
        {
            var fileHash = WorkshopFingerprint.FileHashBytes(file.FullName);

            BinaryPrimitives.WriteUInt64BigEndian(number, (ulong)path.Length);
            hash.AppendData(number);
            hash.AppendData(path);
            BinaryPrimitives.WriteUInt64BigEndian(number, (ulong)file.Length);
            hash.AppendData(number);
            hash.AppendData(fileHash);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private readonly record struct CachedDirectoryContentKey(
        string StatSignature,
        ContentKeyComputeResult Result);
}

internal readonly record struct ContentKeyComputeResult(
    string? Key,
    bool HasSymlink,
    bool IsEmpty)
{
    public static ContentKeyComputeResult Empty => new(null, false, true);
    public static ContentKeyComputeResult SymlinkDetected => new(null, true, false);
    public static ContentKeyComputeResult Success(string key) => new(key, false, false);
}
