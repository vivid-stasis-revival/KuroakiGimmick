// 独立容器回归可在不初始化 SDL/GPU 或编辑器的环境下运行。
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Pipes;
using System.Security.Cryptography;
using KuroakiGimmick.Core;

string temp = Directory.CreateTempSubdirectory("kg-sgv-tests-").FullName;
string workspace = Path.Combine(temp, "workspace");
string output = Path.Combine(temp, "project.sgv");
string unpack = Path.Combine(temp, "unpack");

try
{
    string song = Directory.CreateDirectory(Path.Combine(workspace, "song")).FullName;
    string fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
    foreach (string file in new[] { "FINALE.vsc", "FINALE.vsm" })
        File.Copy(Path.Combine(fixtures, file), Path.Combine(song, file));
    // 工程图像取自仓库内可再分发的应用图标，CI 和本地使用完全相同的二进制输入。
    File.Copy(Path.Combine(fixtures, "Kuroaki.png"), Path.Combine(song, "jacket.png"));
    File.WriteAllText(Path.Combine(workspace, "project.sgv.json"),
        """{"Version":2,"CreatedWith":"test","Chart":"song/FINALE.vsc","Gimmick":"song/FINALE.vsm","Jacket":"song/jacket.png"}""");

    if (args is ["bench", var mode])
    {
        var watch = Stopwatch.StartNew();
        ProjectPackageArchive.Write(workspace, output, mode == "extreme");
        watch.Stop();
        Console.WriteLine($"{mode} input={ProjectPackageTar.Inventory(workspace).Sum(f => f.Length)} bytes " +
            $"archive={new FileInfo(output).Length} bytes save_verify={watch.Elapsed.TotalMilliseconds:F2} ms");
        return;
    }

    if (args is ["large"])
    {
        // 用稀疏源文件与有界管道贯穿实际 TAR 读写，跨越 USTAR 的 8 GiB 字段边界。
        long length = (1L << 33) + 17;
        using (var sparse = File.Create(Path.Combine(song, "large.dat"))) sparse.SetLength(length);
        using var writer = new AnonymousPipeServerStream(PipeDirection.Out);
        using var reader = new AnonymousPipeClientStream(PipeDirection.In, writer.ClientSafePipeHandle);
        var readTask = Task.Run(() => ProjectPackageTar.Read(reader, null, default));
        long count = 0;
        ProjectPackageTar.Write(writer, ProjectPackageTar.Inventory(workspace), n => count = n, default);
        writer.Dispose();
        readTask.GetAwaiter().GetResult();
        Check(count > length, "64-bit PAX length");
        Console.WriteLine($"Verified {count} source bytes through bounded TAR pipeline.");
        return;
    }

    string longFile = new string('曲', 42) + ".txt";
    File.WriteAllText(Path.Combine(song, longFile), "PAX UTF-8");
    ProjectPackageArchive.Write(workspace, output, extreme: true, lightweight: true);
    using (var file = File.OpenRead(output))
    using (var tar = new TarReader(file))
    {
        var names = new HashSet<string>();
        while (tar.GetNextEntry() is { } entry) names.Add(entry.Name);
        Check(names.Contains("project.sgv.json") && names.Contains("song/" + longFile), "lightweight uncompressed PAX");
    }
    ProjectPackageArchive.Extract(output, unpack);
    foreach (var file in ProjectPackageTar.Inventory(workspace))
        Check(FileHash(file.File).SequenceEqual(FileHash(Path.Combine(unpack, file.Name))), "lightweight " + file.Name);
    Directory.Delete(unpack, true);
    using (var raw = File.OpenWrite(output)) raw.SetLength(raw.Length - 1);
    Reject(() => ProjectPackageArchive.Extract(output, unpack));
    Check(!Directory.EnumerateFileSystemEntries(unpack).Any(), "truncated lightweight package left files");
    ProjectPackageArchive.Write(workspace, output);
    // 从文件尾定位索引，只读取固定尺寸的头部与块数字段。
    using (var file = File.OpenRead(output))
    using (var reader = new BinaryReader(file))
    {
        file.Seek(-8, SeekOrigin.End);
        long indexBytes = (reader.ReadUInt32() + 1L) * 4;
        file.Seek(-12 - indexBytes, SeekOrigin.End);
        Check(reader.ReadByte() == 0 && reader.ReadByte() == 1, "single solid XZ block");
        file.Position = 7;
        Check(reader.ReadByte() == 4, "CRC64");
        file.Position = 13;
        Check(reader.ReadByte() == 0 && reader.ReadByte() == 0x21 && reader.ReadByte() == 1 && reader.ReadByte() == 28,
            "single LZMA2 filter with 64 MiB dictionary");
    }
    using (var stream = File.OpenRead(output))
    using (var xz = new ProjectXzStream(stream, false))
    using (var independent = new TarReader(xz))
    {
        var files = new List<string>();
        while (independent.GetNextEntry() is { } entry) files.Add(entry.Name);
        Check(files.Contains("song/" + longFile), "PAX read by System.Formats.Tar");
    }
    byte[] baseline = FileHash(output);
    long normal = new FileInfo(output).Length;
    File.SetLastWriteTimeUtc(Path.Combine(song, "jacket.png"), DateTime.UtcNow.AddYears(-4));
    ProjectPackageArchive.Write(workspace, output);
    Check(FileHash(output).SequenceEqual(baseline), "stable metadata");
    using (var cancel = new CancellationTokenSource())
    {
        try
        {
            ProjectPackageArchive.Write(workspace, output, true, (phase, n) => { if (phase == "Verify") cancel.Cancel(); }, cancel.Token);
            throw new Exception("cancellation ignored");
        }
        catch (OperationCanceledException) { }
    }
    Check(FileHash(output).SequenceEqual(baseline), "cancellation preserves target");
    double lastProgress = 0;
    ProjectPackageArchive.Write(workspace, output, true, (_, value) =>
    {
        if (value < lastProgress || value > 1) throw new Exception("Archive progress left its monotonic 0..1 range.");
        lastProgress = value;
    });
    Check(new FileInfo(output).Length <= normal, "extreme size");
    ProjectPackageArchive.Extract(output, unpack);
    foreach (var file in ProjectPackageTar.Inventory(workspace))
        Check(FileHash(file.File).SequenceEqual(FileHash(Path.Combine(unpack, file.Name))), file.Name);
    Directory.Delete(unpack, true);

    string clean = Path.Combine(temp, "verified.sgv");
    File.Copy(output, clean);
    void Damaged(Action<FileStream> change)
    {
        File.Copy(clean, output, true);
        using (var file = File.Open(output, FileMode.Open, FileAccess.ReadWrite)) change(file);
        Reject(() => ProjectPackageArchive.Extract(output, unpack));
    }
    Damaged(file => file.SetLength(file.Length - 1));
    Damaged(file => { file.Position = file.Length; file.WriteByte(0); });
    Damaged(file => file.SetLength(15));
    Damaged(file =>
    {
        file.Seek(-12, SeekOrigin.End);
        int original = file.ReadByte();
        file.Seek(-1, SeekOrigin.Current);
        file.WriteByte((byte)(original ^ 16));
    });

    // 独立的 .NET PAX 写入器生成时间戳扩展头；解压器应验证头并忽略时间字段。
    using (var file = File.Create(output))
    using (var xz = new ProjectXzStream(file, true))
    {
        using (var standard = new TarWriter(xz, TarEntryFormat.Pax, leaveOpen: true))
        {
            standard.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "project.sgv.json"));
            standard.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "song/" + longFile));
        }
        xz.Finish();
    }
    ProjectPackageArchive.Extract(output, unpack);
    Check(File.Exists(Path.Combine(unpack, "song", longFile)), "standard PAX extraction");
    Directory.Delete(unpack, true);

    void Malformed(params (TarEntryType Type, string Name)[] entries)
    {
        using (var file = File.Create(output))
        using (var xz = new ProjectXzStream(file, true))
        {
            using (var tar = new TarWriter(xz, TarEntryFormat.Ustar, leaveOpen: true))
            {
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, "project.sgv.json"));
                foreach (var e in entries)
                {
                    var entry = new UstarTarEntry(e.Type, e.Name);
                    if (e.Type is TarEntryType.SymbolicLink or TarEntryType.HardLink) entry.LinkName = "../../outside";
                    tar.WriteEntry(entry);
                }
            }
            xz.Finish();
        }
        Reject(() => ProjectPackageArchive.Extract(output, unpack));
        Check(!Directory.EnumerateFileSystemEntries(unpack).Any(), "partial files removed");
    }

    foreach (string name in new[] { "song/../outside", "/outside", "song/C:trap", "song/a\\b", "song/aux.ogg",
                                     "song/data.", "song/CONIN$", "project.sgv.json" })
        Malformed((TarEntryType.RegularFile, name));
    Malformed((TarEntryType.RegularFile, "song/Tree/a"), (TarEntryType.RegularFile, "song/tree/b"));
    Malformed((TarEntryType.RegularFile, "song/é"), (TarEntryType.RegularFile, "song/e\u0301"));
    Malformed((TarEntryType.RegularFile, "song/a"), (TarEntryType.RegularFile, "song/a/b"));
    foreach (var type in new[] { TarEntryType.SymbolicLink, TarEntryType.HardLink, TarEntryType.Fifo })
        Malformed((type, "song/link"));

    // 拒绝未验证候选，既有目标仍为原始字节。
    File.Copy(clean, output, true);
    Directory.CreateDirectory(Path.Combine(workspace, "forbidden"));
    Reject(() => ProjectPackageArchive.Write(workspace, output));
    Check(FileHash(output).SequenceEqual(FileHash(clean)), "failure preserves target");
    Console.WriteLine("SGV archive round-trip, PAX, CRC64, deterministic order, competition, cancellation and invalid archive checks passed.");
}
finally { Directory.Delete(temp, true); }

static byte[] FileHash(string path)
{
    using var file = File.OpenRead(path);
    return SHA256.HashData(file);
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static void Reject(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
    throw new Exception("Malformed archive was accepted.");
}
