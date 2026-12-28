using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace VRCFaceTracking.Core.Services;

internal static class ModulePackageTransfer
{
    internal const long DefaultMaxDownloadBytes = 128L * 1024 * 1024;
    internal const int DefaultMaxArchiveEntries = 256;
    internal const long DefaultMaxTotalUncompressedBytes = 256L * 1024 * 1024;
    internal const long DefaultMaxSingleFileBytes = 128L * 1024 * 1024;
    internal const int MaxRedirects = 5;

    internal static bool IsAllowedDownloadUri(Uri? uri, bool allowInsecureLoopback) =>
        uri is { IsAbsoluteUri: true }
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || (allowInsecureLoopback
                && string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && uri.IsLoopback));

    internal static async Task DownloadToFileAsync(
        Uri? downloadUri,
        string? rawExpectedHash,
        string filePath,
        bool allowInsecureLoopback,
        long maxDownloadBytes,
        CancellationToken cancellationToken)
    {
        if (!IsAllowedDownloadUri(downloadUri, allowInsecureLoopback))
        {
            throw new InvalidOperationException($"Refusing module download from non-HTTPS URL '{downloadUri}'.");
        }

        string? expectedHash = NormalizeExpectedSha256(rawExpectedHash);
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        using var client = new HttpClient(handler, disposeHandler: false);
        using HttpResponseMessage response = await SendFollowingRedirectsAsync(
            client,
            downloadUri!,
            allowInsecureLoopback,
            cancellationToken).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxDownloadBytes)
        {
            throw new InvalidDataException($"Module download exceeds size limit ({contentLength} > {maxDownloadBytes} bytes).");
        }

        await WriteVerifiedFileAsync(response, filePath, expectedHash, maxDownloadBytes, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task ExtractArchiveSafelyAsync(
        string zipPath,
        string destinationDir,
        int maxArchiveEntries,
        long maxTotalUncompressedBytes,
        long maxSingleFileBytes,
        CancellationToken cancellationToken)
    {
        string destinationRoot = Path.GetFullPath(destinationDir);
        string destinationPrefix = destinationRoot.EndsWith(Path.DirectorySeparatorChar)
            ? destinationRoot
            : destinationRoot + Path.DirectorySeparatorChar;

        using ZipArchive archive = await ZipFile.OpenReadAsync(zipPath, cancellationToken).ConfigureAwait(false);
        if (archive.Entries.Count > maxArchiveEntries)
        {
            throw new InvalidDataException($"Archive contains {archive.Entries.Count} entries (limit {maxArchiveEntries}).");
        }

        long totalBytes = 0;
        byte[] buffer = new byte[65536];
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string? outputPath = ResolveSafeEntryPath(entry.FullName, destinationRoot, destinationPrefix);
            if (outputPath == null)
            {
                continue;
            }

            totalBytes = await ExtractEntryAsync(
                entry,
                outputPath,
                buffer,
                totalBytes,
                maxTotalUncompressedBytes,
                maxSingleFileBytes,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsRedirectStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static async Task<HttpResponseMessage> SendFollowingRedirectsAsync(
        HttpClient client,
        Uri initialUri,
        bool allowInsecureLoopback,
        CancellationToken cancellationToken)
    {
        Uri currentUri = initialUri;
        for (int redirectCount = 0; ; redirectCount++)
        {
            HttpResponseMessage response = await client
                .GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!IsRedirectStatus(response.StatusCode))
            {
                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (redirectCount >= MaxRedirects)
            {
                throw new HttpRequestException($"Module download exceeded {MaxRedirects} redirects.");
            }

            if (location == null)
            {
                throw new HttpRequestException("Module download redirect did not include a Location header.");
            }

            currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            if (!IsAllowedDownloadUri(currentUri, allowInsecureLoopback))
            {
                throw new InvalidOperationException($"Refusing module download redirect to non-HTTPS URL '{currentUri}'.");
            }
        }
    }

    private static async Task WriteVerifiedFileAsync(
        HttpResponseMessage response,
        string filePath,
        string? expectedHash,
        long maxDownloadBytes,
        CancellationToken cancellationToken)
    {
        string tempPath = filePath + ".tmp";
        try
        {
            string actualHash = await CopyAndHashAsync(response, tempPath, maxDownloadBytes, cancellationToken).ConfigureAwait(false);
            if (expectedHash != null && !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualHash),
                Encoding.ASCII.GetBytes(expectedHash)))
            {
                throw new InvalidDataException($"Module SHA-256 mismatch: expected {expectedHash}, got {actualHash}.");
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static async Task<string> CopyAndHashAsync(
        HttpResponseMessage response,
        string tempPath,
        long maxDownloadBytes,
        CancellationToken cancellationToken)
    {
        Stream networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (networkStream.ConfigureAwait(false))
        {
            var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            await using (fileStream.ConfigureAwait(false))
            {
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[65536];
                long totalBytes = 0;
                while (true)
                {
                    int read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    totalBytes += read;
                    if (totalBytes > maxDownloadBytes)
                    {
                        throw new InvalidDataException($"Module download exceeds size limit ({maxDownloadBytes} bytes).");
                    }

                    hasher.AppendData(buffer, 0, read);
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                return Convert.ToHexString(hasher.GetHashAndReset());
            }
        }
    }

    private static string? NormalizeExpectedSha256(string? rawHash)
    {
        if (string.IsNullOrWhiteSpace(rawHash))
        {
            return null;
        }

        string trimmed = rawHash.Trim().ToUpperInvariant();
        if (trimmed.StartsWith("SHA256:", StringComparison.Ordinal))
        {
            trimmed = trimmed["SHA256:".Length..].Trim();
        }

        if (trimmed.Length != 64)
        {
            throw new InvalidDataException("Module metadata FileHash is not a valid SHA-256 hex digest.");
        }

        foreach (char ch in trimmed)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'A' and <= 'F')))
            {
                throw new InvalidDataException("Module metadata FileHash is not a valid SHA-256 hex digest.");
            }
        }

        return trimmed;
    }

    private static string? ResolveSafeEntryPath(string entryName, string destinationRoot, string destinationPrefix)
    {
        string normalized = entryName.Replace('\\', '/');
        if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/'))
        {
            return null;
        }

        if (normalized.StartsWith('/') || normalized.Contains(':', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Archive entry '{entryName}' has an unsafe path.");
        }

        string outputPath = Path.GetFullPath(Path.Combine(destinationRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        return outputPath.StartsWith(destinationPrefix, StringComparison.OrdinalIgnoreCase)
            ? outputPath
            : throw new InvalidDataException($"Archive entry '{entryName}' escapes destination folder.");
    }

    private static async Task<long> ExtractEntryAsync(
        ZipArchiveEntry entry,
        string outputPath,
        byte[] buffer,
        long totalBytes,
        long maxTotalUncompressedBytes,
        long maxSingleFileBytes,
        CancellationToken cancellationToken)
    {
        string? outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        long fileBytes = 0;
        Stream entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (entryStream.ConfigureAwait(false))
        {
            var fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            await using (fileStream.ConfigureAwait(false))
            {
                while (true)
                {
                    int read = await entryStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    fileBytes += read;
                    totalBytes += read;
                    if (fileBytes > maxSingleFileBytes)
                    {
                        throw new InvalidDataException($"Archive entry '{entry.FullName}' exceeds size limit ({maxSingleFileBytes} bytes).");
                    }

                    if (totalBytes > maxTotalUncompressedBytes)
                    {
                        throw new InvalidDataException($"Archive exceeds total uncompressed size limit ({maxTotalUncompressedBytes} bytes).");
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return totalBytes;
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _ = e;
        }
    }
}
