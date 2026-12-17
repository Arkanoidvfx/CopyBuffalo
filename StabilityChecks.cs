using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArkCopyBuffer;

static class StabilityChecks
{
    internal static void Run(string dir, Action<bool, string> check)
    {
        check(App.SamePasteTarget(1, 2, 1, 2) && !App.SamePasteTarget(1, 2, 3, 2) && !App.SamePasteTarget(1, 2, 1, 4),
            "delayed Ctrl+V rejects focus changes and reused window handles");
        check(Paster.ClipboardUnchanged(20, 20) && !Paster.ClipboardUnchanged(20, 21) && !Paster.ClipboardUnchanged(0, 0),
            "delayed paste requires the exact clipboard sequence");
        var root = Path.Combine(dir, "stability");
        var store = new HistoryStore(Path.Combine(root, "history.dat"));
        byte[] bytes = "ORIGINAL"u8.ToArray();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        ImageFiles.WriteMedia(store.ImagesDir, hash, bytes, null);
        store.AddMedia(hash, "text", "example.txt", bytes.Length, false, DateTime.UtcNow);
        var first = Paster.PrepareFiles(store.Items[0], store.ImagesDir).paths[0];
        File.WriteAllText(first, "MODIFIED");
        var second = Paster.PrepareFiles(store.Items[0], store.ImagesDir).paths[0];
        check(first != second && File.ReadAllBytes(second).SequenceEqual(bytes), "stability: repeated paste uses original bytes after same-size external edit");
        string pasteRoot = Directory.GetParent(Path.GetDirectoryName(first)!)!.FullName;
        var existingPasteDirs = Directory.GetDirectories(pasteRoot).ToHashSet();
        var damagedBundle = new ClipItem { ImageHash = hash, MediaKind = "files", FileCount = 2 };
        bool pasteFailed = false;
        try { Paster.PrepareFiles(damagedBundle, store.ImagesDir); }
        catch (InvalidDataException) { pasteFailed = true; }
        check(pasteFailed && existingPasteDirs.SetEquals(Directory.GetDirectories(pasteRoot)),
            "stability: preparing a damaged bundle rolls back its paste staging directory");
        var other = Path.Combine(root, "other.txt"); File.WriteAllText(other, "OTHER");
        var bundle = FileBundle.Pack([second, other], 1000000, 2);
        var extracted = FileBundle.Extract(bundle, Path.Combine(root, "bundle"), 2);
        File.WriteAllText(extracted[0], "MODIFIED");
        var repeated = FileBundle.Extract(bundle, Path.Combine(root, "bundle"), 2);
        check(File.ReadAllBytes(repeated[0]).SequenceEqual(bytes), "stability: bundle extraction never reuses externally edited files");
        File.WriteAllText(other + ":Zone.Identifier", "[Other]\r\nZoneId=0\r\n[ZoneTransfer]\r\nZoneId=0\r\nZoneId=3\r\n");
        check(FileBundle.ReadZone(other) == 3, "unrelated fields and duplicate zones cannot downgrade origin");
        var marked = FileBundle.Pack([second, other]);
        var restoredFiles = FileBundle.Extract(marked, Path.Combine(root, "marked"), 2);
        check(!marked.SequenceEqual(bundle) && FileBundle.ReadZone(restoredFiles[0]) == -1 && FileBundle.ReadZone(restoredFiles[1]) == 3,
            "bundles preserve separate origin marks and bind them to the bundle hash");
        FileBundle.WriteZone(restoredFiles[0], 4);
        string archive = Path.Combine(root, "marked.zip");
        FolderArchive.Create(Path.Combine(root, "marked"), archive, CancellationToken.None);
        check(FileBundle.ReadZone(archive) == 4, "folder ZIP inherits the most restrictive file zone");
        store.AddMedia(hash, "text", "example.txt", bytes.Length, false, DateTime.UtcNow, originZone: 3);
        store.Save();
        var saved = new HistoryStore(Path.Combine(root, "history.dat"));
        saved.Load(DateTime.UtcNow);
        check(saved.Items.Count == 2 && FileBundle.ReadZone(Paster.PrepareFiles(saved.Items.Single(i => i.OriginZone == 3), saved.ImagesDir).paths[0]) == 3,
            "equal single-file payloads with distinct zones survive reload and paste");
        File.WriteAllText(Path.Combine(root, "history.dat"), "synthetic corruption");
        new HistoryStore(Path.Combine(root, "history.dat")).Load(DateTime.UtcNow);
        var backup = Directory.GetDirectories(root, "history.corrupt-*.dat.images").Single();
        check(ImageFiles.ReadFull(backup, hash).SequenceEqual(bytes), "stability: corrupt index preserves non-image attachments in quarantine");
        new HistoryStore(Path.Combine(root, "history.dat")).Load(DateTime.UtcNow);
        check(File.Exists(Path.Combine(backup, hash + ".dat")), "stability: next startup retains quarantined attachments");

        byte[] pixels = [0, 0, 255, 255, 0, 0, 255, 255];
        var wide = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        var tall = BitmapSource.Create(1, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        var a = ImageFiles.Normalize(wide); var b = ImageFiles.Normalize(tall);
        check(a.hash != b.hash, "stability: image dimensions distinguish otherwise identical pixel streams");
        var images = new HistoryStore(Path.Combine(root, "captures", "history.dat"));
        ImageFiles.Write(images.ImagesDir, a.hash, a.bgra);
        images.AddImage(a.hash, 2, 1, DateTime.UtcNow);
        using (images.PreserveBlobFiles())
        {
            images.Remove(images.Items[0]);
            check(File.Exists(Path.Combine(images.ImagesDir, a.hash + ".dat")), "stability: deletion cannot remove a pending capture payload");
            images.AddImage(a.hash, 2, 1, DateTime.UtcNow);
        }
        check(ImageFiles.ReadFull(images.ImagesDir, a.hash).Length > 0, "stability: recaptured record retains its payload after deferred deletion");
        using (images.PreserveBlobFiles()) images.Remove(images.Items[0]);
        check(!File.Exists(Path.Combine(images.ImagesDir, a.hash + ".dat")), "stability: genuinely deleted payload is cleaned after writers finish");

        var attachments = new HistoryStore(Path.Combine(root, "attachments", "history.dat"));
        var now = DateTime.UtcNow;
        Parallel.For(0, 8, _ => ImageFiles.WriteMedia(attachments.ImagesDir, hash, bytes, null));
        check(ImageFiles.ReadFull(attachments.ImagesDir, hash).SequenceEqual(bytes)
            && !Directory.EnumerateFiles(attachments.ImagesDir, "*.tmp").Any(), "stability: concurrent writers commit one complete encrypted payload");
        attachments.AddMedia(hash, "text", "first.txt", bytes.Length, false, now);
        attachments.AddMedia(hash, "text", "second.txt", bytes.Length, false, now.AddSeconds(1));
        attachments.AddMedia(hash, "text", "second.txt", bytes.Length, false, now.AddSeconds(2));
        attachments.Save();
        attachments.Load(now.AddSeconds(3));
        check(attachments.Items.Select(i => i.FileName).SequenceEqual(["second.txt", "first.txt"]),
            "stability: identical bytes retain distinct filenames across save and load");
        attachments.Remove(attachments.Items[0]);
        check(ImageFiles.ReadFull(attachments.ImagesDir, hash).SequenceEqual(bytes),
            "stability: deleting one attachment keeps the shared payload for the other filename");
        attachments.Remove(attachments.Items[0]);
        check(!File.Exists(Path.Combine(attachments.ImagesDir, hash + ".dat")), "stability: deleting the final attachment removes its payload");

        attachments.Storage = new StorageSettings(MediaDays: 7);
        attachments.Add("older text", null, null, now.AddDays(-2));
        attachments.AddMedia(hash, "text", "expired.txt", bytes.Length, false, now.AddHours(-25));
        attachments.Add("recent text", null, null, now);
        attachments.ApplyStorage(new StorageSettings(HistoryCount: 2), now);
        check(attachments.Items.Select(i => i.Text).SequenceEqual(["recent text", "older text"]),
            "stability: expired media consumes no retention slot when reducing the history limit");

        var invalidIndex = new HistoryStore(Path.Combine(root, "invalid-index", "history.dat"));
        ImageFiles.WriteMedia(invalidIndex.ImagesDir, hash, bytes, null);
        var indexPath = Path.Combine(root, "invalid-index", "history.dat");
        File.WriteAllBytes(indexPath, ProtectedData.Protect("{}"u8.ToArray(), "ArkCopyBuffer.v1"u8.ToArray(), DataProtectionScope.CurrentUser));
        invalidIndex.Load(now);
        var invalidBackup = Directory.GetDirectories(Path.GetDirectoryName(indexPath)!, "history.corrupt-*.dat.images").Single();
        check(ImageFiles.ReadFull(invalidBackup, hash).SequenceEqual(bytes),
            "stability: an index missing its item list quarantines the original attachments");

        var sharedId = Guid.NewGuid();
        object[] legacyEntries = [
            new { Id = sharedId, Text = "newer", LastUsedAt = now },
            new { Id = sharedId, Text = "duplicate id", LastUsedAt = now.AddSeconds(-1) },
            new { Text = "missing id", LastUsedAt = now.AddSeconds(-2) }
        ];
        File.WriteAllBytes(indexPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(legacyEntries),
            "ArkCopyBuffer.v1"u8.ToArray(), DataProtectionScope.CurrentUser));
        invalidIndex.Load(now);
        var repaired = invalidIndex.Items.Select(i => i.Id).ToArray();
        invalidIndex.Load(now);
        check(repaired.Length == 3 && repaired[0] == sharedId && !repaired.Contains(Guid.Empty) && repaired.Distinct().Count() == 3
            && invalidIndex.Items.Select(i => i.Id).SequenceEqual(repaired),
            "stability: missing and duplicate legacy entry IDs are repaired and stable across reloads");

        var orphans = new HistoryStore(Path.Combine(root, "orphans", "history.dat"));
        ImageFiles.Write(orphans.ImagesDir, a.hash, a.bgra);
        var orphanPath = Path.Combine(orphans.ImagesDir, a.hash + ".dat");
        using (var locked = new FileStream(orphanPath, FileMode.Open, FileAccess.Read, FileShare.Delete))
            orphans.Load(now);
        orphans.Load(DateTime.UtcNow);
        check(orphans.Items.Single().ImageHash == a.hash && File.Exists(Path.Combine(orphans.ImagesDir, a.hash + ".thumb.dat")),
            "stability: an unreadable orphan image and thumbnail survive until a later recovery");

        using var incomplete = new MemoryStream();
        using (var zip = new ZipArchive(incomplete, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var payload = zip.CreateEntry("000/first.txt").Open()) payload.Write(bytes);
            zip.CreateEntry("wrong-index/other.txt");
        }
        string extractRoot = Path.Combine(root, "failed-bundle");
        bool refused = false;
        try { FileBundle.Extract(incomplete.ToArray(), extractRoot, 2); }
        catch (InvalidDataException) { refused = true; }
        check(refused && !Directory.EnumerateFileSystemEntries(extractRoot).Any(),
            "stability: a failed bundle extraction removes already materialized plaintext");
    }
}
