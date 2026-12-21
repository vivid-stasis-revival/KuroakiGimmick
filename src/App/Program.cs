// 在创建图形设备前处理平台启动参数和离线命令，并将交互预览交给 Host 与 Viewer。

using System.Globalization;
using KuroakiGimmick.Core;
using KuroakiGimmick.Graphics;
using KuroakiGimmick.Native;
using KuroakiGimmick.UI;

namespace KuroakiGimmick;

/// <summary>
/// 应用入口：解析命令行、选择交互/检查/导出模式，并统一输出错误与退出码。窗口和 GPU 生命周期由 Host/Viewer 管理。
/// </summary>
internal static class Program
{
#if KG_MOBILE
    internal static int RunMobile(string[] args) => Main(args);
#endif
    /// <summary>
    /// 退出码契约：0 正常结束；1 未捕获异常（已写入 viewer.log）；2 strict 模式或 --inspect 发现错误诊断；130 用户取消视频导出。
    /// 数字解析一律走 InvariantCulture，命令行不随系统区域设置改变含义。
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
#if KG_SWITCH
        args = SwitchPlatform.Initialize(args);
        Console.Error.WriteLine("[K/G boot] launch initialized");
#endif
        // 1. 先捕获系统界面语言，再为命令行与数值解析设置固定的区域规则。
        _ = UiLanguage.SystemLanguage;
#if KG_SWITCH
        Console.Error.WriteLine("[K/G boot] UI language initialized");
#endif
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
#if KG_SWITCH
        Console.Error.WriteLine("[K/G boot] default cultures initialized");
#endif
        // 这一串是所有无人值守模式（自测、检查、导出、截图）。cli 为真时失败只写 stderr，不弹消息框卡住脚本。
        bool cli = args.Any(a => a is "--bake-mobile-shaders" or "--bake-switch-shaders" or "--inspect" or "--render" or "--snapshot" or "--card" or "--smoke-ui" or "--smoke-touch-ui" or "--smoke-workspace-memory" or "--smoke-startup" or "--smoke-mac-menu" or "--smoke-windows-menu" or "--smoke-proxy-guides" or "--proxy-pick-test" or "--reference-layout-test" or "--gimmick-definition-test" or "--write-render-fixture" or "--smoke-text-ui" or "--smoke-i18n" or "--rust-engine-test" or "--rust-timeline-test" or "--rust-bridge-test" or "--rust-audio-test");
        string startupLanguage = UiLanguage.SystemLanguage;
        cli |= args.Contains("--sgv-crash-fixture") || args.Contains("--sgv-test") || args.Contains("--large-chart-test") || args.Contains("--chart-size-test") || args.Contains("--mpf-test") || args.Contains("--smoke-size-warning") || args.Contains("--parallel-export-test") || args.Contains("--render-workers-default-test") || args.Contains("--hom-preview-test") || args.Contains("--dock-layout-test") || args.Contains("--smoke-dock-window");
        try
        {
            // 2. 优先处理 shader 烘焙、自检等可在工程装配之前完成的命令。
            if (args.Length >= 3 && args[0] == "--bake-mobile-shaders")
            {
                MobileShaderPack.Bake(args[1], args[2], args.Skip(3));
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--bake-switch-shaders")
            {
                SwitchShaderPack.Bake(args[1], args.Skip(2));
                return 0;
            }
#if KG_SWITCH || KG_MOBILE
            if (args.Contains("--render"))
                throw new PlatformNotSupportedException("MP4 export requires a desktop FFmpeg process.");
#endif
            // 后端覆盖必须早于任何 GPU 设备创建；否则显式 --force-vulkan 仍可能先创建平台默认后端。
            if (args.Contains("--force-vulkan")) Sdl.ForceGpuDriver("vulkan");
            // 自测与 --version/--help 在解析工程之前返回：它们不需要 Session，也不应为了跑一次检查去解码音频。
            if (args.Contains("--version"))
            {
                Console.WriteLine("KuroakiGimmick " + Paths.BuildRevision);
                return 0;
            }
            if (args.Contains("--help") || args.Contains("-h"))
            {
                Console.WriteLine(Help);
                return 0;
            }
            if (args.Contains("--proxy-pick-test")) return ProxyPickingChecks.Run();
            if (args.Contains("--hom-preview-test")) return HomPreviewChecks.Run();
            if (args.Contains("--dock-layout-test")) return DockLayoutChecks.Run();
            if (args.Contains("--chart-size-test")) return ChartSizeChecks.Run();
            if (args.Contains("--large-chart-test"))
            {
                IntervalIndexChecks.Run();
                VsmLookupChecks.Run();
                EditorSnapshotChecks.Run();
                LargeChartLoadingChecks.Run();
                DensePreviewChecks.Run();
                return 0;
            }
#if !KG_MOBILE && !KG_SWITCH
            if (args is ["--sgv-crash-fixture", var fixture]) return ProjectLifecycleChecks.RunCrashFixture(fixture);
#endif
            if (args.Contains("--sgv-test"))
            {
                ProjectCollectionChecks.Run();
                return ProjectLifecycleChecks.Run();
            }
            if (args.Contains("--mpf-test"))
            {
                MpfScriptChecks.Run();
                // MPF 语言回归由 KenomaGMK 的 Runtime.Tests 单独执行。
                MpfRuntimeChecks.Run();
                Cgmk1141Checks.Run();
                Cgmk1142Checks.Run();
                MusicControlChecks.Run();
                MpfSourceChecks.Run();
                return MpfSourceEditorChecks.Run();
            }
            if (args.Contains("--render-workers-default-test")) return RenderWorkerDefaultsChecks.Run();
            if (args.Contains("--gimmick-definition-test")) return GimmickDefinitionChecks.Run();
            if (args.Contains("--reference-layout-test")) return ReferenceMarkdownChecks.Run();
            if (args.Contains("--rust-audio-test"))
            {
                OptimizationAudioBridge.SelfTest();
                NoteFeedbackChecks.Run();
                return 0;
            }
            if (args.Contains("--rust-engine-test"))
            {
                RustEngineBridge.SelfTest();
                return 0;
            }
            if (args.Contains("--rust-timeline-test"))
            {
                HostTimeline.SelfTest();
                return 0;
            }
            if (args.Contains("--rust-bridge-test"))
            {
                RustEngineBridge.NoteMotionSelfTest();
                return 0;
            }
            // 3. 解析工程输入与命令行覆盖值，随后创建用于检查、预览或导出的会话。
            var options = Parse(args);
            if (!cli)
            {
                startupLanguage = UiLanguage.Resolve(options.GetValueOrDefault("language") ?? ViewerSettings.Load().UiLanguage);
                CheckStartupAssets();
            }
            bool overwriteExports = options.ContainsKey("overwrite") || ViewerSettings.Load().OverwriteExports;
            var path = options.GetValueOrDefault("file");
            string? projectPath = null;
            // ReadProject 只解析工程并把相对路径解析成绝对路径（基准是工程文件所在目录，不是当前工作目录）；此处还没有任何资源被加载。
            var p = path == null ? Session.EmptyProject() : Session.ReadProject(path, out projectPath);
            // changed 记录命令行是否覆盖过工程字段；有覆盖时 Viewer 不再套用用户偏好，以免把显式指定的参数改回去。
            bool changed = false;
            void Set(string key, Action<string> action)
            {
                if (options.TryGetValue(key, out var value))
                {
                    action(value);
                    changed = true;
                }
            }
            // 命令行给的路径按当前工作目录展开成绝对路径——它不属于工程文件，不适用工程相对解析规则。
            Set("game-ui", v => p.GameUi = Path.GetFullPath(v));
            Set("ui-font", v => p.GameUiFont = v);
            Set("song-name", v => p.SongName = v);
            Set("song-artist", v => p.SongArtist = v);
            Set("song-level", v => p.SongLevel = v);
            if (options.ContainsKey("no-ui"))
            {
                p.GameUiEnabled = false;
                changed = true;
            }
            // --render-width 只改离屏分辨率，不改 320×180 逻辑空间；两个 delay 与 --offset 单位都是毫秒。
            Set("render-width", v => p.RenderWidth = int.Parse(v, CultureInfo.InvariantCulture));
            p.EnhanceAuto = options.ContainsKey("enhance-auto") || options.ContainsKey("dj-auto");
            Set("lane-beam-opacity", v =>
            {
                int percent = int.Parse(v, CultureInfo.InvariantCulture);
                if (percent is < 0 or > 100) throw new ArgumentException("Lane beam opacity must be 0..100.");
                p.LaneBeamOpacity = percent / 100d;
            });
            Set("visual-delay", v => p.VisualDelayMs = double.Parse(v, CultureInfo.InvariantCulture));
            Set("audio-delay", v => p.AudioDelayMs = double.Parse(v, CultureInfo.InvariantCulture));
            Set("note-alignment", v => p.NoteAlignment = v.ToLowerInvariant() switch
            {
                "top" => 0,
                "bottom" => 1,
                _ => throw new ArgumentException("--note-alignment must be top or bottom.")
            });
            Set("gimmick-definition", v => p.GimmickDefinition = Path.GetFullPath(v));
            Set("window-motion", v => p.WindowMotion = Path.GetFullPath(v));
            Set("vsm", v => p.Gimmick = Path.GetFullPath(v));
            Set("vsp", v => p.Images = Path.GetFullPath(v));
            Set("audio", v => p.Audio = Path.GetFullPath(v));
            Set("jacket", v => p.Jacket = Path.GetFullPath(v));
            Set("fx-profile", v => p.FxProfile = Path.GetFullPath(v));
            Set("room", v => p.RoomPreset = GameFxProfile.NormalizePreset(v));
            Set("play-mode", v => p.PlayMode = NativePlayMode.Normalize(v));
            Set("bpm", v => p.Bpm = double.Parse(v, CultureInfo.InvariantCulture));
            Set("offset", v => p.OffsetMs = double.Parse(v, CultureInfo.InvariantCulture));
            Set("profile", v => p.Profile = v);
            // 覆盖值到此全部应用完毕，CPU 资源只构建一次。绝不能为了多覆盖一个选项再 new 一次 Session——那会重复解码音频、重建粒子。
            var session = new Session(p, projectPath);
            if (p.EnhanceAuto && !session.CanEnhanceAuto)
                throw new InvalidDataException($"EnhanceAuto: {session.Score.NoteCount:N0} judgements exceed the chart event limit.");
            if (options.ContainsKey("inspect"))
            {
                // 绘制前的报告：只反映解析与资源装载结果。真实 shader 错误只可能出现在绘制后的 --snapshot --report 里。
                double? inspectionTime = options.TryGetValue("time", out var at) ? double.Parse(at, CultureInfo.InvariantCulture) : null;
                Console.WriteLine(session.Report(inspectionTime));
                return session.Chart.Diagnostics.Any(d => d.Error) ? 2 : 0;
            }
            if (options.ContainsKey("render") && session.IsEmpty)
            {
                throw new InvalidDataException("Load a chart or VSM before exporting.");
            }
#if KG_IOS
            var host = new Host(cli && !options.ContainsKey("smoke-workspace-memory")); // Main 返回后由 UIKit 的帧回调管理。
#else
            using var host = new Host(cli && !options.ContainsKey("smoke-workspace-memory"));
#endif
            Console.Error.WriteLine("Build: " + Paths.BuildRevision);
            Console.Error.WriteLine("GPU: " + host.Device);
            if (options.ContainsKey("parallel-export-test")) return ParallelExportChecks.Run(host.Gpu);
#if !KG_MOBILE && !KG_SWITCH
            if (options.ContainsKey("smoke-size-warning"))
            {
                bool shown = NativeRiskMessageBox.TryShow(host.Window,
                    ChartSizeWarningText.Get(UiLanguage.Resolve(options.GetValueOrDefault("language")) == UiLanguage.Chinese), out bool accepted);
                Console.WriteLine($"Native size warning: shown={shown}, confirmed={accepted}; settings unchanged.");
                return shown ? 0 : 1;
            }
#endif
            if (options.ContainsKey("render"))
            {
                using var canvas = new Canvas(host.Gpu);
                using var renderer = new SceneRenderer(canvas);
                double Number(string key, double fallback) => options.TryGetValue(key, out var s) ? double.Parse(s,
                    CultureInfo.InvariantCulture) : fallback;
                var output = options.GetValueOrDefault("out") ?? throw new ArgumentException("--render requires --out output.mp4");
                // start/end 是秒；高度按 16:9 由宽度推出，不单独给 --height，避免导出非谱面比例的画面。
                int width = (int)Number("width", 1920);
                var exportOptions = new ExportOptions(Path.GetFullPath(output), Number("start", 0), Number("end", session.Duration),
                    (int)Number("fps", 60), width, width * 9 / 16, session.Project.Notes && !options.ContainsKey("no-notes"),
                    session.Project.PostProcessing && !options.ContainsKey("no-fx"), overwriteExports,
                    options.TryGetValue("render-workers", out var workers) ? int.Parse(workers, CultureInfo.InvariantCulture)
                        : ViewerSettings.ValidRenderWorkers(ViewerSettings.Load().VideoRenderWorkers));
                if (options.TryGetValue("hit-sound", out var soundName))
                    exportOptions = exportOptions with { HitSound = new(NoteHitSound.Load(NoteHitSound.Folder, soundName), 1, true) };
                using var job = new VideoExport(canvas, renderer, session, exportOptions);
                ConsoleCancelEventHandler cancel = (_, e) =>
                {
                    e.Cancel = true;
                    job.Cancel();
                };
                Console.CancelKeyPress += cancel;
                try
                {
                    int logged = -1;
                    while (!job.Completed && !job.Cancelled && job.Error == null)
                    {
                        while (Sdl.SDL_PollEvent(out var e))
                        {
                            // 0x100 = SDL_EVENT_QUIT。即便无窗口导出也要抽干事件队列，否则系统会判定进程无响应。
                            if (e.Type == 0x100)
                            {
                                job.Cancel();
                            }
                        }
                        job.Tick();
                        int pct = (int)(job.Progress * 100);
                        if (pct / 10 != logged)
                        {
                            logged = pct / 10;
                            Console.Error.WriteLine($"{pct}% / {job.Status}");
                        }
                        Sdl.SDL_Delay(1);
                    }
                }
                finally
                {
                    Console.CancelKeyPress -= cancel;
                }
                if (job.Error != null)
                {
                    throw new IOException(job.Error);
                }
                // 用户中断按 130 报出（等价于 SIGINT），与"导出失败"区分开，脚本不应把它当错误重试。
                if (job.Cancelled)
                {
                    return 130;
                }
                Console.WriteLine(Path.GetFullPath(output));
                return options.ContainsKey("strict") && session.Chart.Diagnostics.Any(d => d.Error) ? 2 : 0;
            }
            bool workspaceMemoryTest = options.ContainsKey("smoke-workspace-memory");
            string? startupTestSettings = options.ContainsKey("smoke-startup") || options.ContainsKey("smoke-touch-ui") || workspaceMemoryTest
                ? Path.Combine(Path.GetTempPath(), "kuroaki-startup-settings-" + Guid.NewGuid().ToString("N"), "settings.json") : null;
            if (workspaceMemoryTest)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(startupTestSettings!)!);
                if (File.Exists(ViewerSettings.SettingsPath)) File.Copy(ViewerSettings.SettingsPath, startupTestSettings!);
            }
#if KG_IOS
            var viewer = new Viewer(host, session, silent: cli && !workspaceMemoryTest, applyPreferences: !changed,
#else
            using var viewer = new Viewer(host, session, silent: cli && !workspaceMemoryTest, applyPreferences: !changed,
#endif
                uiLanguage: options.GetValueOrDefault("language"), showStartup: path == null && (!cli || options.ContainsKey("smoke-startup")),
                initialPath: path, settingsPath: startupTestSettings);
            // 单帧截图必须抓到最终布局，而不是入场动画那一帧全透明的画面。
            if (options.ContainsKey("snapshot") || options.ContainsKey("smoke-ui") || options.ContainsKey("smoke-startup") || options.ContainsKey("smoke-text-ui") || options.ContainsKey("smoke-proxy-guides") || options.ContainsKey("smoke-i18n")) viewer.SetUiAnimationsForTest(false);
            if (options.ContainsKey("smoke-startup"))
            {
                string output = Path.GetFullPath(options.GetValueOrDefault("out", "KuroakiStartup.ppm"));
                try
                {
                    viewer.SmokeStartupUi(output);
                }
                finally
                {
                    if (startupTestSettings != null && Directory.Exists(Path.GetDirectoryName(startupTestSettings)))
                        Directory.Delete(Path.GetDirectoryName(startupTestSettings)!, true);
                }
                Console.WriteLine(output);
                return 0;
            }
            if (options.ContainsKey("smoke-touch-ui"))
            {
                viewer.SetUiAnimationsForTest(false);
                viewer.SmokeTouchUi();
                Console.WriteLine("Touch pan/pinch, deferred insertion and mouse regression passed (synthetic SDL events).");
                return 0;
            }
            if (options.ContainsKey("smoke-mac-menu"))
            {
                viewer.SmokeMacMenu();
                return 0;
            }
            if (options.ContainsKey("smoke-windows-menu"))
            {
                viewer.SmokeWindowsMenu();
                return 0;
            }
            if (options.ContainsKey("editor")) viewer.OpenEditor();
            if (options.ContainsKey("smoke-dock-window"))
            {
                viewer.SmokeDockNative();
                return 0;
            }
            if (options.TryGetValue("proxy", out var proxyId))
                viewer.ConfigureProxyPreview(int.Parse(proxyId, CultureInfo.InvariantCulture), options.ContainsKey("proxy-solo"), options.ContainsKey("proxy-crop"));
            if (options.ContainsKey("settings"))
            {
                viewer.OpenSettings();
            }
            if (options.ContainsKey("manual")) viewer.OpenReferenceForTest(options.GetValueOrDefault("reference"));
            if (options.ContainsKey("smoke-i18n")) viewer.SmokeLocalization();
            if (options.ContainsKey("smoke-ui"))
            {
                viewer.SmokeUi();
                Console.WriteLine("UI shortcuts, frame stepping and export markers passed.");
            }
            if (options.TryGetValue("write-render-fixture",out var renderFixtureDirectory))
            {
                viewer.WriteRenderFixture(renderFixtureDirectory);
                return 0;
            }
            if (options.ContainsKey("smoke-text-ui")) viewer.SmokeTextUi();
            if (options.ContainsKey("smoke-proxy-guides")) viewer.SmokeProxyGuides();
            // --snapshot --card 截的是带覆盖层的界面；单独 --card 写出的是卡片本身。
            if (options.ContainsKey("card") && options.ContainsKey("snapshot")) viewer.OpenInfoCard();
            if (options.ContainsKey("card") && !options.ContainsKey("snapshot"))
            {
                // 卡片是独立的 16:9 图像，与界面截图无关，因此不经 --snapshot 那条路。
                // --width 覆盖设置里的导出尺寸，便于批量生成；不给就用用户设置的那一档。
                string output = Path.GetFullPath(options.GetValueOrDefault("out",
                    Path.Combine(Paths.Output, "card.png")));
                int? width = options.TryGetValue("width", out var cardWidth)
                    ? int.Parse(cardWidth, CultureInfo.InvariantCulture) : null;
                viewer.SaveInfoCardTo(output, width, overwriteExports);
                Console.WriteLine(output);
                return options.ContainsKey("strict") && session.Chart.Diagnostics.Any(d => d.Error) ? 2 : 0;
            }
            if (options.ContainsKey("snapshot") || options.ContainsKey("smoke-ui") || options.ContainsKey("smoke-text-ui") || options.ContainsKey("smoke-proxy-guides") || options.ContainsKey("smoke-i18n"))
            {
                // --time 单位是秒，缺省取 45 秒这一通常已进入演出主体的位置。
                double time = options.TryGetValue("time", out var t) ? double.Parse(t, CultureInfo.InvariantCulture) : 45;
                viewer.SetTime(time);
                if(options.TryGetValue("pass-capture",out var tracePath))
                {
                    Directory.CreateDirectory(tracePath);
                    if(Directory.EnumerateFileSystemEntries(tracePath).Any())throw new IOException("Pass capture requires an empty directory.");
                    viewer.Renderer.CaptureNextFramePasses=Path.GetFullPath(tracePath);
                }
                viewer.Draw(1440, 940, sceneCapture: options.ContainsKey("scene") || options.ContainsKey("pass-capture"));
                string output = Path.GetFullPath(options.GetValueOrDefault("out", "KuroakiGimmick.ppm"));
                // --scene 取渲染器离屏结果，否则取带 GUI 覆盖层的界面目标；两者不是同一张图。
                ExportFiles.Write(output, overwriteExports,
                    temporary => viewer.Canvas.SavePpm(options.ContainsKey("scene") ? viewer.Renderer.Final : viewer.UiTarget, temporary));
                Console.WriteLine(output);
                if (options.ContainsKey("report"))
                {
                    // 必须在 Draw 之后写：只有绘制后的报告才可能包含真实的 shader 编译与纹理错误。
                    ExportFiles.WriteText(Path.GetFullPath(options["report"]), session.Report(time), overwriteExports);
                }
                return options.ContainsKey("strict") && session.Chart.Diagnostics.Any(d => d.Error) ? 2 : 0;
            }
            if (workspaceMemoryTest)
            {
                try
                {
                    viewer.SmokeWorkspaceMemory();
                }
                finally
                {
                    if (File.Exists(startupTestSettings)) File.Delete(startupTestSettings);
                }
                return 0;
            }
#if KG_IOS
            MobilePlatform.StartFrameLoop(host, viewer);
#else
            viewer.Run();
#endif
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            try
            {
                Directory.CreateDirectory(Paths.LogDirectory);
                File.AppendAllText(Path.Combine(Paths.LogDirectory, "viewer.log"), DateTimeOffset.Now + "\n" + ex + "\n\n");
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
            {
            }
            // 日志写不进去也不能掩盖原始异常：吞掉 IO 失败，继续把错误呈现给用户并返回 1。
            if (!cli)
            {
                try
                {
                    if (ex is StartupAssetsException)
                    {
                        string message = startupLanguage == UiLanguage.Chinese
                            ? "找不到素材，点击确认后，Kuroaki/Gimmick 将自杀。"
                            : "BRO WHERE TF ARE THE ASSETS\nPress OK to make Kuroaki/Gimmick commit suicide.";
                        Sdl.SDL_ShowSimpleMessageBox(0x20, "WHERE R U", message, 0);
                    }
                    else
                        Sdl.SDL_ShowSimpleMessageBox(0x10, "KuroakiGimmick", ex.Message + "\n\nSee viewer.log for details.", 0);
                }
                catch (Exception)
                {
                }
            }
            return 1;
        }
        finally
        {
            try
            {
                PerformanceStats.WriteConfiguredReport();
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine("Profile report: " + ex.Message);
            }
        }
    }

    sealed class StartupAssetsException(Exception inner) : Exception("Required startup assets are missing or unusable.", inner);

    // 在创建窗口/GPU 前检查，避免缺素材时先出现半初始化的主窗口。
    static void CheckStartupAssets()
    {
        try
        {
            foreach (string relative in new[] { "App/Kuroaki.png", "Brand/kuroaki.png" })
            {
                string path = Path.Combine(Paths.Assets, relative);
                if (!File.Exists(path)) throw new FileNotFoundException("Missing startup asset: " + path, path);
            }
            _ = NoteSkinProfile.Load(Paths.Assets);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            throw new StartupAssetsException(ex);
        }
    }

    /// <summary>
    /// 把参数拆成 flags（出现即 "true"）与 values（必须紧跟一个取值），未知选项直接抛错而不是静默忽略。
    /// 位置参数只允许一个，存入 "file" 键。
    /// </summary>
    static Dictionary<string, string> Parse(string[] args)
    {
        var p = new Dictionary<string, string>();
        var flags = new HashSet<string>
        {
            "editor",
            "manual",
            "strict",
            "overwrite",
            "inspect",
            "render",
            "snapshot",
            "card",
            "smoke-ui", "smoke-touch-ui",
            "smoke-dock-window",
            "smoke-workspace-memory", "smoke-startup",
            "smoke-mac-menu",
            "smoke-windows-menu",
            "smoke-size-warning",
            "parallel-export-test",
            "smoke-text-ui",
            "smoke-proxy-guides",
            "smoke-i18n",
            "enhance-auto", "dj-auto",
            "no-notes",
            "no-fx",
            "no-ui",
            "scene",
            "proxy-solo",
            "proxy-crop",
            "settings",
            // Main 在解析之前就消费掉了，这里登记只是为了它不撞上"Unknown option"。
            "force-vulkan"
        };
        var values = new HashSet<string>
        {
            "proxy",
            "language",
            "reference",
            "window-motion",
            "report",
            "pass-capture",
            "gimmick-definition",
            "out",
            "time",
            "start",
            "end",
            "fps",
            "width",
            "vsm",
            "vsp",
            "audio",
            "jacket",
            "fx-profile",
            "room",
            "play-mode",
            "game-ui",
            "ui-font",
            "song-name",
            "song-artist",
            "song-level",
            "note-alignment",
            "write-render-fixture",
            "render-width",
            "render-workers",
            "hit-sound",
            "lane-beam-opacity",
            "visual-delay",
            "audio-delay",
            "bpm",
            "offset",
            "profile"
        };
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--"))
            {
                if (p.ContainsKey("file"))
                {
                    throw new ArgumentException("Only one chart/project positional argument is allowed.");
                }
                p["file"] = args[i];
                continue;
            }
            var key = args[i][2..];
            if (flags.Contains(key))
            {
                p[key] = "true";
                continue;
            }
            if (!values.Contains(key))
            {
                throw new ArgumentException("Unknown option --" + key);
            }
            if (++i >= args.Length)
            {
                throw new ArgumentException("Missing value for --" + key);
            }
            p[key] = args[i];
        }
        return p;
    }

    // 版本号从 Paths 取，别在这里再写一遍：上一次改版本就漏了这行，--help 一直报着旧号。
    static string Help => "KuroakiGimmick " + Paths.BuildRevision + " / C# + SDL3 GPU (Metal / Direct3D 12)\n" + Usage;

    const string Usage = """

    KuroakiGimmick [chart.vsb | chart.vsc | gimmick.vsm | images.vsp | song-folder | project.sgv | legacy.sgv.json]
    KuroakiGimmick --inspect chart.vsb [--vsm file.vsm] [--vsp file.vsp]
    KuroakiGimmick --render project.sgv --out clip.mp4
                        [--start 30] [--end 45] [--fps 60] [--width 1920]
                        [--no-notes] [--no-fx] [--hit-sound "Note 1.ogg"] [--lane-beam-opacity 0..100] [--enhance-auto]
    KuroakiGimmick --snapshot project.sgv --time 45 --out ui.ppm [--scene] [--pass-capture empty-directory]
    Info card:  --card chart.vsb --out card.png [--width 1280|1920|2560|3840]
                        (16:9 PNG for the chart's difficulty; default follows Settings)
    UI language: --language auto|zh-CN|en (also available in Settings)
    Parallel video rendering: --render-workers N (max/default: available logical CPU cores; minimum 1; Settings > Export)
    Proxy preview: --snapshot --proxy 4 [--proxy-solo] [--proxy-crop] --time 60
    Touch input check (SDL/GPU, synthetic events): --smoke-touch-ui
    Native dock window check (SDL/GPU, sample project): --smoke-dock-window
    Proxy guide check: --smoke-proxy-guides --time 0 --out proxy-guides.ppm
    Proxy picking (no SDL): --proxy-pick-test
    HOM preview replay budget (no SDL): --hom-preview-test
    Dock tree and workspace persistence (no SDL): --dock-layout-test
    Object definition compatibility (no SDL/assets): --gimmick-definition-test
    Documentation Markdown/layout (no SDL): --reference-layout-test
    UI localization check: --smoke-i18n [--editor] --out i18n.ppm
    KuroakiGimmick --editor Samples/EditorDemo/demo.sgv.json
    Native self-tests (no SDL): --rust-bridge-test (motion), --rust-engine-test (VSC/VSM/BPM),
                               --rust-timeline-test (tracks), --rust-audio-test (PCM decode).
    Engine overrides (set before launch; override Settings > Performance):
      KG_RUST_ENGINE=auto|off|verify|required (default auto; compatibility preference selects off)
      KG_RUST_BRIDGE=auto|off|verify|required (note motion; default follows calculation engine)
      KG_AUDIO_ENGINE=optimization|nvorbis (default optimization; legacy uses NVorbis/FFmpeg)
      KG_AUDIO_CACHE=0|1 / KG_PARALLEL_LOADING=0|1 (default 1)
      KG_RUST_AUDIO_REQUIRED=1 (fail on native decode errors in optimization mode)
      KG_LOAD_PROFILE=1 / KG_RUST_TIMELINE_PROFILE=1 (load/frame timing logs)
    Rust engine/timeline/audio tests require a matching kg_native_core sidecar library.
    KuroakiGimmick --manual [--reference vsm.row.57]
    KuroakiGimmick --manual --reference vsm.row.57 --snapshot --out reference.ppm
    KuroakiGimmick --write-render-fixture <empty-directory>
    KuroakiGimmick /path/project.sgv --smoke-text-ui --time 0 --out text-ui.ppm
    Add --strict to snapshot/render to exit 2 on resource/renderer diagnostics.
    Add --overwrite to allow replacing existing exports (also available in Settings).
    Snapshot: --report frame.json writes the post-render report, including shader errors.
    Inspect: --time SECONDS also evaluates foreground FX visibility at that time.

    Original HUD: --game-ui /path/GameUI --ui-font Default|Monaco [--no-ui]
                 Original font resource names are also accepted.
                  --song-name NAME --song-artist ARTIST --song-level 14+
                  --note-alignment top|bottom (same option as VS; default top)
                  --render-width 320|640|1280|1920|2560|3840 --visual-delay MS --audio-delay MS
    Optional: --room auto|gameplay|plaudite|angelstar|scarletdeath|extendnova|sekaisen|starcrashers|none
              --play-mode rhythm|story
              --window-motion ENCORE_cgmk_config.json
              --gimmick-definition gimmick-object.json
              --fx-profile room.fx.json --jacket jacket.jpg --audio song.ogg --bpm 174 --offset 0 --profile auto|core|<manifest-alias>
    GPU: --force-vulkan pins the SDL_GPU backend to Vulkan instead of the platform default
              (Metal on macOS, Direct3D 12 on Windows). No fallback: if Vulkan cannot be
              created, startup fails with the SDL error. macOS needs MoltenVK installed.
    F1: open the read-only VSM/Custom Gimmick reference (available in Viewer and Editor).
    No arguments: open an empty workspace. Song folders auto-associate chart, VSM, images, text and music.
    Note skin: Assets/NoteSkinFull/NotesExact (preferred) or Assets/Notes; press R to reload.
    Ogg/Vorbis preview is built in. MP4 export and other audio formats require FFmpeg.
    KUROAKI_FFMPEG may point to a specific FFmpeg executable.
    """;
}
