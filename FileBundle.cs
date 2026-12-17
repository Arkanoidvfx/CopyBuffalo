using System.IO;
using System.IO.Compression;

namespace ArkCopyBuffer;

/// <summary>Несколько скопированных файлов в одном зашифрованном объекте истории.</summary>
static class FileBundle
{
    public const long MaxBytes = 200L * 1024 * 1024; // верхняя граница; старые пакеты читаются после снижения лимита захвата
    public const int MaxFiles = 100;
    static readonly DateTimeOffset ZipTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Preserve the security zone without copying download URLs into history or new files.
    internal static int ReadZone(string path)
    {
        try
        {
            using var stream = File.OpenRead(path + ":Zone.Identifier");
            if (stream.Length > 64 * 1024) return 4;
            using var reader = new StreamReader(stream);
            bool transfer = false;
            int highest = -1;
            while (reader.ReadLine() is { } line)
            {
                if (line.TrimStart().StartsWith('[')) transfer = line.Trim().Equals("[ZoneTransfer]", StringComparison.OrdinalIgnoreCase);
                if (!transfer) continue;
                int separator = line.IndexOf('=');
                if (separator < 0 || !line[..separator].Trim().Equals("ZoneId", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(line[(separator + 1)..], out int zone) || zone is < 0 or > 4) return 4;
                highest = Math.Max(highest, zone);
            }
            return highest >= 0 ? highest : 4; // Treat malformed marks as restricted.
        }
        catch (FileNotFoundException) { return -1; }
    }

    internal static void WriteZone(string path, int zone)
    {
        if (zone == -1) return;
        if (zone is < 0 or > 4) throw new InvalidDataException("Invalid file zone");
        File.WriteAllText(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId={zone}\r\n");
        if (ReadZone(path) != zone) throw new IOException("Cannot preserve file zone");
    }

    public static byte[] Pack(IReadOnlyList<string> paths, long maxBytes = 100L * 1024 * 1024, int maxFiles = MaxFiles)
    {
        if (maxBytes is < 1 or > MaxBytes || maxFiles is < 2 or > MaxFiles || paths.Count < 2 || paths.Count > maxFiles)
            throw new InvalidDataException("Invalid file bundle limits");
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            for (int i = 0; i < paths.Count; i++)
            {
                using var input = File.OpenRead(paths[i]);
                var entry = zip.CreateEntry($"{i:D3}/{Path.GetFileName(paths[i])}", CompressionLevel.NoCompression);
                entry.Comment = ReadZone(paths[i]).ToString(System.Globalization.CultureInfo.InvariantCulture);
                entry.LastWriteTime = ZipTime; // одинаковый набор файлов даёт одинаковый хэш
                using var target = entry.Open();
                CopyLimited(input, target, buffer, ref total, maxBytes);
            }
        return output.ToArray();
    }

    public static string[] Extract(byte[] bytes, string dir, int expectedCount)
    {
        if (expectedCount is < 2 or > MaxFiles || bytes.Length > MaxBytes + 1024 * 1024)
            throw new InvalidDataException("Invalid file bundle");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        if (zip.Entries.Count != expectedCount) throw new InvalidDataException("File count changed");
        dir = Path.Combine(dir, Guid.NewGuid().ToString("N"));
        var paths = new string[expectedCount];
        var buffer = new byte[81920];
        long total = 0;
        Directory.CreateDirectory(dir);
        try
        {
            for (int i = 0; i < expectedCount; i++)
            {
                var entry = zip.Entries[i];
                var name = entry.Name;
                if (entry.FullName != $"{i:D3}/{name}" || name is "" or "." or ".." ||
                    Path.GetFileName(name) != name || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    entry.Length > MaxBytes - total)
                    throw new InvalidDataException("Invalid file bundle entry");
                var folder = Path.Combine(dir, $"{i:D3}");
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, name);
                using var input = entry.Open();
                long before = total;
                using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    CopyLimited(input, target, buffer, ref total, MaxBytes);
                // Older bundles have no origin data. Treat these unrestricted file types as downloads.
                WriteZone(path, entry.Comment switch
                {
                    "" => 3,
                    "-1" => -1,
                    [>= '0' and <= '4'] => entry.Comment[0] - '0',
                    _ => throw new InvalidDataException("Invalid file zone")
                });
                if (total - before != entry.Length) throw new InvalidDataException("Incomplete file bundle entry");
                paths[i] = path;
            }
            return paths;
        }
        catch
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log(ex); }
            throw;
        }
    }

    static void CopyLimited(Stream input, Stream output, byte[] buffer, ref long total, long maxBytes)
    {
        int read;
        while ((read = input.Read(buffer)) != 0)
        {
            if (read > maxBytes - total) throw new InvalidDataException("File bundle exceeds size limit");
            output.Write(buffer, 0, read);
            total += read;
        }
    }
}
