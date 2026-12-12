// 检查移动端资源包、导入路径及不同平台的 shader 缓存。

using System.IO.Compression;
using KuroakiGimmick.Core;
using KuroakiGimmick.Native;
using KuroakiGimmick.Graphics;
using static KuroakiGimmick.Native.Sdl;

namespace KuroakiGimmick.MobileChecks;

internal static class Checks
{
    static void Assert(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
    static void Reject(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return;
        }
        throw new Exception(message);
    }
    static void CheckResourcePack(string resources, string root)
    {
        string input = Path.Combine(root, "pack-input", "Assets");
        foreach (string name in new[] { "Brand", "Notes", "NoteSkinFull" })
        {
            string source = Path.Combine(resources, name);
            if (!Directory.Exists(source)) continue;
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(input, name, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }
        Assert(MobileAssetPack.Ready(input), "Resource pack without baked shaders rejected.");
        string zip = Path.Combine(root, "resource-pack.zip");
        ZipFile.CreateFromDirectory(Path.GetDirectoryName(input)!, zip);
        string destination = Path.Combine(root, "install");
        Directory.CreateDirectory(Path.Combine(destination, "Assets"));
        File.WriteAllText(Path.Combine(destination, "Assets", "user-file.txt"), "preserve");
        string installed = MobileAssetPack.Install(zip, destination);
        Assert(MobileAssetPack.Ready(installed), "Resource pack installation failed.");
        Assert(Directory.GetDirectories(destination, "Assets-previous-*").Length == 1, "Previous resources not preserved.");
        Assert(Directory.GetDirectories(destination, "AssetImport-*").Length == 0, "Successful import left staging directories.");
        foreach (string entry in new[] { "../escape", "/absolute", "Assets/../escape", "Assets\\escape" })
        {
            string invalid = Path.Combine(root, "bad-" + Guid.NewGuid().ToString("N") + ".zip");
            using (var archive = ZipFile.Open(invalid, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry(entry).Open())) writer.Write("bad");
            Reject(() => MobileAssetPack.Install(invalid, destination), "Unsafe resource ZIP accepted.");
            Assert(MobileAssetPack.Ready(installed), "Failed import damaged working resources.");
            Assert(Directory.GetDirectories(destination, "AssetImport-*").Length == 0, "Failed import left staging directories.");
        }
        Console.WriteLine("Resource ZIP checks passed: pack-free install, backup preservation, traversal and staging cleanup.");
    }
    /// <summary>冷启动前收到的工程、执行中的复制、失败及后续打开请求保持原顺序。</summary>
    static void CheckSharedProjects()
    {
        using var firstCopy = new ManualResetEventSlim();
        MobilePlatform.ImportSharedProject(() => { firstCopy.Wait(); return "first.sgv"; });
        MobilePlatform.ImportSharedProject(() => throw new IOException("Test copy failed."));
        MobilePlatform.ImportSharedProject(() => "second.sgv");
        Assert(!MobilePlatform.TakeSharedProject(out _), "Incomplete shared project became visible.");
        firstCopy.Set();
        string? path = null;
        bool Take() => MobilePlatform.TakeSharedProject(out path);
        Assert(SpinWait.SpinUntil(Take, 5000) && path == "first.sgv", "Cold-start project was lost.");
        Reject(() => SpinWait.SpinUntil(Take, 5000), "Failed copy became a valid project.");
        Assert(SpinWait.SpinUntil(Take, 5000) && path == "second.sgv", "A failed copy blocked the next shared project.");
        Assert(!MobilePlatform.TakeSharedProject(out _), "Duplicate project delivery.");
        Console.WriteLine("PASS mobile SGV inbox: cold start, streaming copy completion, order, failure and next delivery.");
    }
    static void CheckChartExports(string root)
    {
        string song = Directory.CreateDirectory(Path.Combine(root, "Songs", "聖夜讚歌")).FullName;
        string chart = Path.Combine(song, "ENCORE.vsc"), original = Path.Combine(song, "ENCORE.vsm");
        File.WriteAllText(chart, "0,3,0,b:120\n0,0,0\n");
        File.WriteAllText(original, "!obj:obj_base_gimmick\n");
        File.WriteAllBytes(Path.Combine(song, "grid.png"), [1, 2, 3]);
        const string vsm = "!obj:obj_base_gimmick\n0,0,linear,1,1,pra,0\n";
        var input = new ChartExportInput(new ViewerProject { Chart = chart }, null, vsm,
            System.Text.Encoding.UTF8.GetBytes(vsm), "{}", [original], [],
            ImageText: "#Layer\nbg,1\n#Image\nbg:\nstatic,grid,grid.png,0,10,10\n", ImageRoot: song);
        string Output(string name) => MobilePlatform.SavePath(null, name);
        foreach (var kind in new[] { ChartExportKind.Vsm, ChartExportKind.VsmAndConfig, ChartExportKind.VspAndAssets, ChartExportKind.ChartFolder })
        {
            var plan = ChartExport.Prepare(input, kind, Output(kind.ToString()));
            ChartExport.Write(plan);
            string folder = kind == ChartExportKind.ChartFolder ? plan.Destination : Path.GetDirectoryName(plan.Destination)!;
            foreach (var item in plan.Files)
                Assert(File.ReadAllBytes(Path.Combine(folder, item.Name)).SequenceEqual(item.Data ?? File.ReadAllBytes(item.Source!)),
                    "Incorrect exported bytes: " + item.Name);
        }
        if (OperatingSystem.IsMacOS())
        {
            Assert(root.StartsWith("/var/", StringComparison.Ordinal), "Test must exercise the Apple /var alias.");
            Reject(() => ChartExport.Prepare(input, ChartExportKind.Vsm, "/private" + original, overwrite: true),
                "An alias allowed overwriting the original.");
            Reject(() => ChartExport.Prepare(input, ChartExportKind.ChartFolder, "/private" + song + "/nested"),
                "An alias allowed a nested chart export.");
            var link = Directory.CreateSymbolicLink(Output("redirect"), song);
            Reject(() => ChartExport.Prepare(input, ChartExportKind.Vsm, Path.Combine(link.FullName, "escape.vsm")),
                "An application-created output link was allowed.");
            File.CreateSymbolicLink(Path.Combine(song, "linked.png"), Path.Combine(song, "grid.png"));
            Reject(() => ChartExport.Prepare(input with { ImageText = input.ImageText!.Replace("grid.png", "linked.png") },
                ChartExportKind.VspAndAssets, Output("unsafe.vsp")), "An application-created input link was allowed.");
        }
        Console.WriteLine("PASS mobile chart exports: VSM, config, VSP, folder, protected sources and nested links");
    }

    static int Main(string[] args)
    {
        CheckSharedProjects();
        if (args.SequenceEqual(["--shared-projects"])) return 0;
        string root = Path.Combine(Path.GetTempPath(), "kg-mobile-checks-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsMacOS() && root.StartsWith("/private/var/", StringComparison.Ordinal)) root = root[8..];
        string original = Environment.CurrentDirectory;
        try
        {
            KuroakiGimmick.Core.OptimizationEngineSettings.Apply(new() { UnlimitedChartSize = true });
            Assert(!KuroakiGimmick.Core.ChartLoadLimits.Unlimited, "Mobile honored a desktop-only unlimited setting.");
            KuroakiGimmick.Core.OptimizationEngineSettings.Apply(new());
            Assert(!typeof(Checks).Assembly.GetManifestResourceNames().Any(n => n.Contains("Assets.Gimmicks") || n.EndsWith("VsmReference.json") || n.EndsWith("JacketCatalog.json")), "Private resources were embedded in external-assets build.");
            if (args.Length > 1) CheckResourcePack(args[1], root);
            string assets = Path.Combine(root, "Assets");
            Directory.CreateDirectory(assets);
            MobilePlatform.Configure(root, assets, (_, _, _, complete) => complete([]));
            if (args.SequenceEqual(["--export-paths"]))
            {
                CheckChartExports(root);
                return 0;
            }
            if (args.SequenceEqual(["--shader-fallback"]))
            {
                const string fragment = "uniform vec4 tint; out vec4 fragColor; void main(){fragColor=tint;}";
                foreach (var format in new[] { GpuShaderFormat.SpirV, GpuShaderFormat.Msl })
                {
                    foreach (var src in new[] { SceneRenderer.CompositeFragmentSource, CustomEffects.CombineFragmentSource })
                        Assert(ShaderCompiler.Compile(src, false, format).Samplers.Length > 0, "Startup stage lost samplers.");
                    var shader = ShaderCompiler.Compile(fragment, false, format);
                    Assert(shader.Uniforms.Single().Name == "tint", "Fallback lost uniform layout.");
                    Assert(format == GpuShaderFormat.SpirV ? BitConverter.ToUInt32(shader.Code) == 0x07230203 :
                        shader.Code[^1] == 0 && System.Text.Encoding.UTF8.GetString(shader.Code).Contains(shader.Entry),
                        "Wrong shader payload.");
                    Assert(ReferenceEquals(shader, ShaderCompiler.Compile(fragment, false, format)), "Fallback cache missed.");
                }
                Reject(() => ShaderCompiler.Compile("not GLSL", false, GpuShaderFormat.SpirV), "Invalid GLSL accepted.");
                Console.WriteLine("No-pack mobile shader fallback passed (SPIR-V and MSL).");
                return 0;
            }
            Assert(MobilePlatform.SavePath("test.vsm", "chart") == Path.Combine(root, "Exports", "chart.vsm"), "Default extension or save directory changed.");
            foreach (string invalid in new[] { "../escape.json", "../..", "/tmp/escape", "a\\b.json", ".", "..", "" })
                Reject(() => MobilePlatform.SavePath(null, invalid), "Save path escaped the sandbox.");
            File.WriteAllLines(Path.Combine(root, "launch.args"), ["Songs/demo", "--render-width", "640"]);
            Assert(MobilePlatform.LaunchArguments().SequenceEqual(new[] { "Songs/demo", "--render-width", "640" }), "Launch arguments changed.");
            string zip = Path.Combine(root, "valid.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("Song/chart.vsc").Open())) writer.Write("chart");
                using (var writer = new StreamWriter(archive.CreateEntry("Song/audio/music.ogg").Open())) writer.Write("audio");
            }
            string imported = MobilePlatform.ExpandImport(zip);
            Assert(File.ReadAllText(Path.Combine(imported, "audio/music.ogg")) == "audio", "Song import lost relative paths.");
            zip = Path.Combine(root, "malicious.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("../../escape.txt").Open());
                writer.Write("escape");
            }
            int before = Directory.GetDirectories(Path.Combine(root, "Songs")).Length;
            Reject(() => MobilePlatform.ExpandImport(zip), "ZIP traversal accepted.");
            Assert(!File.Exists(Path.Combine(root, "escape.txt")) && Directory.GetDirectories(Path.Combine(root, "Songs")).Length == before,
                "Failed import leaked files or staging directories.");
            int checkedPacks = 0;
            foreach (string platform in new[] { "android", "ios" })
            {
                string destination = Path.Combine(assets, "MobileShaders");
                if (Directory.Exists(destination)) Directory.Delete(destination, true);
                Directory.CreateDirectory(destination);
                var files = Directory.GetFiles(Path.Combine(args[0], platform, "MobileShaders"), "*.kgms");
                Assert(files.Length >= 6, "Built-in mobile shaders are missing.");
                foreach (string file in files)
                {
                    string copy = Path.Combine(destination, Path.GetFileName(file));
                    File.Copy(file, copy);
                    using var reader = new BinaryReader(File.OpenRead(file));
                    reader.ReadInt32();
                    reader.ReadInt32();
                    var format = (GpuShaderFormat)reader.ReadUInt32();
                    bool vertex = reader.ReadBoolean();
                    string source = reader.ReadString();
                    var compiled = MobileShaderPack.LoadIfPresent(source, vertex, format) ?? throw new Exception("Pack not found.");
                    Assert(compiled.Code.Length > 0 && compiled.Entry.Length > 0, "Empty shader payload.");
                    Assert(compiled.Uniforms.Select((u, i) => u.Offset == i * 16).All(x => x), "Uniform ABI changed.");
                    Reject(() => MobileShaderPack.LoadIfPresent(source, vertex, format == GpuShaderFormat.Msl ? GpuShaderFormat.SpirV : GpuShaderFormat.Msl), "Cross-platform shader accepted.");
                    File.AppendAllText(copy, "trailing data");
                    Reject(() => MobileShaderPack.LoadIfPresent(source, vertex, format), "Trailing shader corruption accepted.");
                    checkedPacks++;
                }
            }
            Console.WriteLine($"Mobile checks passed: save paths, literal arguments, song ZIP import, traversal cleanup, {checkedPacks} shader packs and format/corruption rejection.");
            return 0;
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
