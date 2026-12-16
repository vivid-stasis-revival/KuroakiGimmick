// 空会话的欢迎层。所有工程解析仍由 LoadPaths 在后台执行。

using KuroakiGimmick.Core;
using KuroakiGimmick.Core.Editing;
using KuroakiGimmick.Graphics;
using KuroakiGimmick.Native;
using System.Runtime.InteropServices;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    bool startup, startupInput, startupLoadPending;
    int startupScroll;
    bool showingRecovery;
    readonly Dictionary<string, string> recoveryTitles = [];
    IReadOnlyList<string> StartupPaths => showingRecovery ? recoveryPaths : preferences.RecentProjects;
    List<string> recoveryPaths = [];

    /// <summary>进入欢迎页时刷新可恢复的本机草稿，仅查看名称和最后修改时间。</summary>
    void RefreshRecoveryList()
    {
        showingRecovery = false;
        recoveryPaths.Clear();
        recoveryTitles.Clear();
        var folder = new DirectoryInfo(Path.Combine(ProjectBackups.UserDirectory, "ProjectRecovery"));
        try
        {
            if (!folder.Exists) return;
            foreach (var file in folder.EnumerateFiles("*.recovery.sgv.json").OrderByDescending(file => file.LastWriteTimeUtc))
            {
                recoveryPaths.Add(file.FullName);
                recoveryTitles[file.FullName] = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
        }
    }

    string? startupTip;
    bool startupTipVisible;
    string[] startupTips = [], tipLines = [];
    (string Text, float Width, string Language) tipLayout;
    Rect tipBounds, tipUp, tipDown;
    int tipScroll, tipMaxScroll;
    float startupScale = 1;

    void RefreshStartupTip()
    {
        startupTip = FunTips.Pick(startupTips, startupTip);
        tipScroll = 0;
    }
    bool StartupVisible => startup || startupAlpha > .001f;

    /// <summary>
    /// 最近列表每帧都要重画，标题却要读同目录的歌曲信息文件；按路径缓存，最近列表一变就整体作废。
    /// 列表只在 RememberRecentSource 里变化，因此缓存不会落后于用户新打开的歌。
    /// </summary>
    readonly Dictionary<string, string> recentTitles = [];

    readonly Dictionary<string, CancellationTokenSource> recentTitleReads = [];
    readonly SemaphoreSlim recentTitleReader = new(1);

    string RecentTitle(string path)
    {
        if (recentTitles.TryGetValue(path, out var title)) return title;
        if (!IsPackage(path) && !path.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase))
            return recentTitles[path] = RecentSource.Title(path);

        // Large legacy SGVs can have images before the JSON in the solid XZ stream.
        // Never decompress on the window thread; the row remains clickable during lookup.
        var read = new CancellationTokenSource();
        recentTitleReads[path] = read;
        recentTitles[path] = RecentSource.FileName(path);
        _ = Task.Run(async () =>
        {
            try
            {
                await recentTitleReader.WaitAsync(read.Token);
                string resolved;
                try { resolved = RecentSource.Title(path, read.Token); }
                finally { recentTitleReader.Release(); }
                actions.Enqueue(() =>
                {
                    if (!recentTitleReads.TryGetValue(path, out var active) || active != read) return;
                    recentTitleReads.Remove(path);
                    read.Dispose();
                    if (recentTitles[path] == resolved) return;
                    recentTitles[path] = resolved;
                    RequestNativeMenuRefresh();
                });
            }
            catch (OperationCanceledException) { }
        });
        return recentTitles[path];
    }

    /// <summary>
    /// 原生菜单构建时要一次拿到全部标题，走的是启动页同一个缓存：两处入口显示的字必须一样，
    /// 也不该为了装一次菜单把同一批歌曲信息重复读一遍。
    /// </summary>
    RecentSource.Item[] RecentItems() =>
        [.. preferences.RecentProjects.Select(path => new RecentSource.Item(path, RecentTitle(path)))];

    void RememberRecentSource(string? path)
    {
        if (!preferences.RememberRecentSource(path)) return;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path!));
        recentTitles.Remove(path);
        if (recentTitleReads.Remove(path, out var stale)) stale.Cancel();
        RequestNativeMenuRefresh();
        if (!persistRecentProjects) return;
        try
        {
            preferences.Persist(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = L.Get("Settings could not be saved: ") + ex.Message;
        }
    }

    /// <summary>
    /// 欢迎层里的打开动作。对话框、拖放与最近列表走的都是这一条，加载完一律停在 viewer：
    /// 打开是"看"，要编辑再由 VIEW → EDITOR / VIEWER 或工作区里的按钮显式进入。
    /// </summary>
    void LoadFromStartup(string[] paths)
    {
        if (Busy || paths.Length == 0) return;
        if (editor?.Dirty == true)
        {
            startup = false;
            if (GuardUnsaved(() => LoadFromStartup(paths))) return;
        }
        startupLoadPending = true;
        LoadPaths(paths);
        if (loading == null)
        {
            startupLoadPending = false;
            startup = true;
        }
    }

    void BeginStartupDialog(bool folder = false)
    {
        if (Busy || dialogOpen) return;
        startup = false;
        held = click = false;
        Dialog(false, null, paths => LoadFromStartup(paths), cancelled: () => startup = true, folder: folder, projectFiles: !folder);
    }

    void FinishStartupLoad(bool loaded)
    {
        if (!startupLoadPending) return;
        if (loaded)
        {
            startup = false;
            held = click = false;
        }
        else startup = true;
        startupLoadPending = false;
    }

    /// <summary>欢迎层先于工作区手势和快捷键接收事件；关闭的淡出帧也继续吞掉输入。</summary>
    bool HandleStartupInput(Sdl.Event e)
    {
        if (!StartupVisible) return false;
        if (e.Type is 0x100 or Sdl.WindowCloseRequested) return false;
        if (e.WindowID != 0 && e.WindowID != Sdl.SDL_GetWindowID(host.Window)) return false;
        if (e.Type == 0x1000 && startup)
        {
            string? path = Marshal.PtrToStringUTF8(e.DropData);
            if (path != null) LoadFromStartup([path]);
            return true;
        }
        if (e.Type is 0x400 or 0x401 or 0x402)
        {
            mouseX = e.X;
            mouseY = e.Y;
            if (e.Type == 0x401 && e.Button == 1 && startup && !dialogOpen)
            {
                float x = mouseX / startupScale, y = mouseY / startupScale;
                if (e.Clicks >= 2 && e.Clicks % 2 == 0 && startupTips.Length > 1 &&
                    tipBounds.Contains(x, y) && !tipUp.Contains(x, y) && !tipDown.Contains(x, y))
                {
                    RefreshStartupTip();
                    click = held = false;
                    return true;
                }
                click = true;
                held = true;
            }
            if (e.Type == 0x402 && e.Button == 1) held = false;
        }
        if (e.Type == 0x403 && startup)
        {
            if (tipBounds.Contains(mouseX / startupScale, mouseY / startupScale))
                tipScroll = Math.Clamp(tipScroll - Math.Sign(e.WheelY) * 3, 0, tipMaxScroll);
            else
                startupScroll = Math.Clamp(startupScroll - Math.Sign(e.WheelY), 0, Math.Max(0, StartupPaths.Count - 1));
        }
        if (e.Type == 0x300 && e.Repeat == 0 && startup)
        {
            if (e.Scan == 41 && !dialogOpen)
            {
                startup = false;
                held = click = false;
            }
            else if (e.Scan == 18 && (e.Modifiers & 0x0CC0) != 0 && !Busy)
                BeginStartupDialog();
        }
        return true;
    }

    // w/h 已经包含工作区缩放和窗口适配，不再乘屏幕 DPI。放大一部分给字和按钮，
    // 余下的宽高用于减少提示折行、显示更多最近工程；超宽屏不沿长边无限拉伸。
    static (Rect Card, float Scale) StartupLayout(int w, int h)
    {
        float fit = Math.Min(w / 1440f, h / 940f);
        float scale = Math.Clamp(1 + .6f * (fit - 1), 1, 2);
        float vw = w / scale, vh = h / scale;
        float width = Math.Min(vw - 36, Math.Clamp(vw * 2 / 3, 960, 1240));
        float height = Math.Min(vh - 36, Math.Clamp(vh * .72f, 690, 780));
        return (new((vw - width) / 2, (vh - height) / 2, width, height), scale);
    }

    void DrawStartup(int w, int h)
    {
        if (!StartupVisible)
        {
            startupTipVisible = false;
            tipBounds = default;
            return;
        }
        if (!startupTipVisible)
        {
            startupTips = FunTips.Load();
            RefreshStartupTip();
            RefreshRecoveryList();
            startupTipVisible = true;
        }
        Canvas.Clip(null);
        using var fade = Canvas.Opacity(startupAlpha);
        Canvas.Fill(new(0, 0, w, h), Color.Hex(0x03060B, .87f));
        var (bounds, scale) = StartupLayout(w, h);
        startupScale = scale;
        using var projection = new Canvas.UiScaleScope(Canvas, scale);
        var pointer = (mouseX, mouseY);
        mouseX /= scale;
        mouseY /= scale;
        try
        {
            DrawStartupCard(bounds with { Y = bounds.Y + (1 - startupAlpha) * 10 });
        }
        finally
        {
            (mouseX, mouseY) = pointer;
        }
    }

    void DrawStartupCard(Rect card)
    {
        Canvas.Fill(card, panel);
        Canvas.Border(card, soft);
        Canvas.Fill(new(card.X, card.Y, 5, card.H), red);
        Canvas.Quad(logo, new(card.X + 28, card.Y + 25, 52, 52), Color.White);
        Text("KUROAKI", card.X + 94, card.Y + 25, 25, white, true);
        Text("GIMMICK", card.X + 95, card.Y + 55, 11, soft, true);
        Text(Paths.BuildRevision, card.X + card.W - 168, card.Y + 43, 12, muted, true, 140);
        Divider(card.X + 28, card.Y + 100, card.W - 56);

        float left = card.X + 28;
        float split = card.X + Math.Max(210, card.W * .32f + Math.Max(0, card.W - 960) * .2f);
        float right = split + 28, rightWidth = card.X + card.W - 28 - right;
        Label(L.Get("OPEN PROJECT"), left, card.Y + 128);
        startupInput = startup;
        try
        {
            if (Button(L.Get("OPEN PROJECT / FILE"), new(left, card.Y + 159, split - left - 24, 43), primary: true, enabled: !Busy))
            {
                BeginStartupDialog();
            }
            if (Button(L.Get("OPEN SONG FOLDER"), new(left, card.Y + 212, split - left - 24, 35), enabled: !Busy))
                BeginStartupDialog(folder: true);
            Text(L.Get("Open .sgv or legacy .sgv.json projects."), left, card.Y + 263, 11, muted,
                max: split - left - 25);
            bool showStatus = startupLoadPending || message.StartsWith(L.Get("Load failed: "), StringComparison.Ordinal);
            if (showStatus)
                Text(message, left, card.Y + 301, 11, red, max: split - left - 25);
            DrawStartupTip(left, card.Y + (showStatus ? 342 : 316), split - left - 25, card.Y + card.H - 90);
            if (Button(L.Get("SETTINGS"), new(left, card.Y + card.H - 69, split - left - 24, 34)))
            {
                startup = false;
                OpenSettings();
                click = false;
            }

            Canvas.Fill(new(split, card.Y + 126, 1, card.H - 154), line);
            Label(L.Get(showingRecovery ? "Recovery drafts" : "RECENTLY OPENED"), right, card.Y + 128);
            if (recoveryPaths.Count > 0 && Button(L.Get(showingRecovery ? "RECENTLY OPENED" : "Recover edits"),
                new(card.X + card.W - 165, card.Y + 115, 137, 30), enabled: !Busy))
            {
                showingRecovery = !showingRecovery;
                startupScroll = 0;
            }
            var recent = StartupPaths;
            float rowHeight = Math.Clamp((card.H - 234) / ViewerSettings.MaxRecentProjects, 48, 55);
            int visibleRows = Math.Max(1, (int)((card.H - 234) / rowHeight + .001f));
            startupScroll = Math.Clamp(startupScroll, 0, Math.Max(0, recent.Count - visibleRows));
            if (recent.Count == 0)
                Text(L.Get("No recent projects yet."), right, card.Y + 183, 13, muted, max: rightWidth);
            for (int row = 0; row < visibleRows && row + startupScroll < recent.Count; row++)
            {
                string path = recent[row + startupScroll];
                bool exists = File.Exists(path) || Directory.Exists(path);
                float y = card.Y + 158 + row * rowHeight;
                var item = new Rect(right, y, rightWidth, rowHeight - 4);
                if (Button("", item, enabled: exists && !Busy, key: "startup-recent:" + path))
                {
                    click = false;
                    LoadFromStartup([path]);
                }
                string name = showingRecovery ? recoveryTitles[path] : RecentTitle(path);
                float textWidth = rightWidth - (exists ? 22 : 95);
                y += (rowHeight - 48) / 2;
                Text(name, right + 11, y + 5, 14, exists ? white : muted, max: textWidth);
                Text(path, right + 11, y + 25, 10, muted, max: textWidth);
                if (!exists) Text(L.Get("MISSING"), right + rightWidth - 83, y + 14, 10, red, true, 75);
            }
            if (recent.Count > visibleRows)
                Text(L.Get("Scroll for more projects"), right, card.Y + card.H - 37, 10, muted, max: rightWidth);
        }
        finally
        {
            startupInput = false;
        }
    }

    void DrawStartupTip(float x, float y, float width, float bottom)
    {
        tipBounds = tipUp = tipDown = default;
        if (startupTip == null || width < 40 || bottom - y < 75) return;
        tipBounds = new(x, y, width, bottom - y);
        // 长信只在内容、语言或面板宽度变化时重新测量；原始空行和终端列间空格保留。
        if (tipLayout != (startupTip, width, L.Language))
        {
            tipLayout = (startupTip, width, L.Language);
            tipLines = WrapStartupTip(startupTip, width);
        }
        int rows = (int)((bottom - y - 24 + 2) / 18);
        tipMaxScroll = Math.Max(0, tipLines.Length - rows);
        tipScroll = Math.Clamp(tipScroll, 0, tipMaxScroll);
        Label(L.Get("TIP"), x, y);
        if (tipMaxScroll > 0 && width >= 106)
        {
            tipUp = new(x + width - 56, y - 5, 26, 23);
            tipDown = new(x + width - 26, y - 5, 26, 23);
            if (Button("^", tipUp, enabled: tipScroll > 0, key: "tip-up"))
                tipScroll = Math.Max(0, tipScroll - rows);
            if (Button("v", tipDown, enabled: tipScroll < tipMaxScroll, key: "tip-down"))
                tipScroll = Math.Min(tipMaxScroll, tipScroll + rows);
        }
        for (int i = 0; i < rows && tipScroll + i < tipLines.Length; i++)
            Text(tipLines[tipScroll + i], x, y + 24 + i * 18, 12, muted, max: width);
    }

    string[] WrapStartupTip(string text, float width)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string rest = paragraph;
            while (fonts.Measure(rest, 12) > width)
            {
                int count = 0;
                while (count < rest.Length)
                {
                    int next = count + System.Globalization.StringInfo.GetNextTextElementLength(rest.AsSpan(count));
                    if (count > 0 && fonts.Measure(rest[..next], 12) > width) break;
                    count = next;
                }
                int space = rest.LastIndexOf(' ', count - 1);
                if (space > 0) count = space + 1;
                lines.Add(rest[..count]);
                rest = rest[count..];
            }
            lines.Add(rest);
        }
        return lines.ToArray();
    }

    void SmokeStartupTips()
    {
        var saved = (startupTips, startupTip, tipScroll);
        try
        {
            // 使用独立夹具，允许作者自由修改、替换或清空 tips.json。
            string letter = string.Join("\n\n", Enumerable.Repeat("Welcome  to KG  /  欢迎使用 KuroakiGimmick", 14)) + "\nend";
            startupTips = [letter, "Next tip"];
            foreach (double uiScale in new[] { 1, .75, 1.5 })
            {
                var view = UiViewport.Create(2056, 1479, 4112, 2958, 2, 2, new WorkspaceLayout { UiScale = uiScale });
                int w = view.Width, h = view.Height;
                var (card, scale) = StartupLayout(w, h);
                if (card.W * scale < w * .60f || card.W * scale > w - 36 || card.H * scale < h * .55f ||
                    card.H * scale > h - 36 || Math.Abs((card.X * 2 + card.W) * scale - w) > .01f)
                    throw new Exception("Startup card escaped the viewport or did not adapt to UI scale.");
                startupTip = letter;
                tipScroll = 0;
                Draw(w, h);
                if (tipMaxScroll == 0 || string.Concat(tipLines) != letter.Replace("\n", "") ||
                    !tipLines.Contains("") || tipLines[^1] != "end")
                    throw new Exception("Long tip lost text, spacing or its last line.");
                void Press(float x, float y, byte count)
                {
                    Handle(new Sdl.Event { Type = 0x401, Button = 1, Clicks = count, X = x * scale, Y = y * scale });
                    Draw(w, h);
                    Handle(new Sdl.Event { Type = 0x402, Button = 1, X = x * scale, Y = y * scale });
                }
                int recent = startupScroll;
                float x = tipBounds.X + 10, y = tipBounds.Y + 35;
                Press(x, y, 1);
                Handle(new Sdl.Event { Type = 0x403, WheelY = -1 });
                if (startupTip != letter || tipScroll == 0 || startupScroll != recent)
                    throw new Exception("Tip click or wheel affected the wrong control.");
                for (int i = 0; i < 10 && tipScroll < tipMaxScroll; i++)
                    Press(tipDown.X + 5, tipDown.Y + 5, 2);
                if (startupTip != letter || tipScroll != tipMaxScroll)
                    throw new Exception("Cannot page through long tips.");
                Press(x, y, 2);
                if (startupTip != "Next tip" || tipScroll != 0 || !startup)
                    throw new Exception("Double-click did not switch and reset the tip.");
                Press(x, y, 2);
                if (startupTip != letter) throw new Exception("Double-click repeated the same tip.");
                if (Environment.GetEnvironmentVariable("KG_STARTUP_LAYOUT_SCREENSHOT") is { } prefix)
                {
                    startupTip = FunTips.Load().LastOrDefault();
                    Draw(w, h);
                    Canvas.SavePpm(UiTarget, $"{prefix}-{w}.ppm");
                }
            }
            Console.WriteLine("PASS welcome layout: 75/100/150%, long tips, wheel, paging and double click");
        }
        finally
        {
            (startupTips, startupTip, tipScroll) = saved;
            Draw(1440, 940);
        }
    }

    /// <summary>真实 SDL 输入与 GPU 绘制的启动页检查；调用方使用 silent Viewer，测试不会写用户设置。</summary>
    /// <param name="screenshot">用于验证启动界面的截图路径。</param>
    public void SmokeStartupUi(string screenshot)
    {
        if (!startup || !Current.IsEmpty) throw new Exception("Startup smoke requires an empty welcome session.");
        string sample = Path.GetFullPath("Samples/EditorDemo/demo.sgv.json");
        if (!File.Exists(sample)) throw new FileNotFoundException("Startup smoke sample is missing.", sample);
        string missing = Path.Combine(Path.GetTempPath(), "kuroaki-missing-" + Guid.NewGuid().ToString("N") + ".sgv.json");
        // 截图里要有一行真正的歌：谱面文件名本身就是难度，列表该显示的是曲名 / 曲师 @ 难度 等级。
        // 只用于这一帧，画完立刻删掉，后面的点击断言用的还是下面几个固定条目。
        string song = Path.Combine(Path.GetTempPath(), "kuroaki-startup-song-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(song);
        File.WriteAllText(Path.Combine(song, "ENCORE.vsc"), "0,3,0\n1000,0,0\n");
        File.WriteAllText(Path.Combine(song, "info.json"), """
        {"name":"Scarlet Death","artist":"lexycat","has_encore":true,"chart_id":"ftv2026r33",
         "difficulty_display_4":"17","enc_data":{"audio_id":"music_chart_scarlet.ogg"}}
        """);
        preferences.RecentProjects = [missing, song, sample];
        try
        {
            var metadata = SongMetadata.Load(new ViewerProject { Chart = Path.Combine(song, "ENCORE.vsc") }, new Chart());
            string filename = ProjectFileName(metadata.ChartId, "ENCORE");
            if (filename != "ftv2026r33.sgv" || SaveName(filename, true) != "ftv2026r33.sgv.json" ||
                ProjectFileName(null, "ENCORE") != "ENCORE.sgv" || ProjectFileName("../outside", "ENCORE") != "ENCORE.sgv")
                throw new Exception("Project filename must use a safe chart_id or fall back to the chart stem.");
            Draw(1440, 940);
            // 用固定文本验证自动换行，使检查独立于随包提示内容。
            startupTip = "小贴士：拖动播放头，再添加字幕。 Tips stay stable while the welcome page is visible.";
            startupTipVisible = true;
            Draw(1440, 940);
            string? shown = startupTip;
            Draw(1440, 940);
            if (startupTip != shown) throw new Exception("Welcome tip changed during drawing.");
            Draw(800, 600);
            Draw(1440, 940);
            Canvas.SavePpm(UiTarget, screenshot);
            SmokeStartupTips();
            // 断言的正是绘制循环取标题的那个函数：谱面文件名是 ENCORE，列表里必须是这首歌。
            if (RecentTitle(song) != "Scarlet Death / lexycat @ BACKSTAGE  LV.17")
            {
                throw new Exception("Startup recent row did not show the song: " + RecentTitle(song));
            }
        }
        finally
        {
            Directory.Delete(song, true);
        }
        if (!UiBlockingOverlayVisible) throw new Exception("Startup did not block the workspace.");
        bool before = notes;
        Handle(new Sdl.Event { Type = 0x300, Scan = 17 });
        if (notes != before) throw new Exception("Startup allowed a workspace shortcut through.");
        double position = transport.Position;
        Handle(new Sdl.Event { Type = 0x403, WheelY = 1 });
        if (transport.Position != position) throw new Exception("Startup allowed wheel seeking through.");
        preferences.UiAnimations = true;
        Handle(new Sdl.Event { Type = 0x300, Scan = 41 });
        Draw(1440, 940);
        if (!UiClosingOverlay) throw new Exception("Startup fade did not block closing input.");
        Handle(new Sdl.Event { Type = 0x300, Scan = 17 });
        if (notes != before) throw new Exception("Closing startup allowed a shortcut through.");
        startup = true;
        preferences.UiAnimations = false;
        Draw(1440, 940);
        string chart = Path.GetFullPath("Samples/EditorDemo/ENCORE.vsc");
        nint dropped = Marshal.StringToCoTaskMemUTF8(chart);
        try
        {
            Handle(new Sdl.Event { Type = 0x1000, DropData = dropped });
        }
        finally
        {
            Marshal.FreeCoTaskMem(dropped);
        }
        if (loading == null || !loading.Wait(TimeSpan.FromSeconds(30)))
            throw new Exception("Startup chart load did not start or timed out.");
        Update();
        if (startup || Current.IsEmpty || preferences.RecentProjects[0] != chart)
            throw new Exception("Opening a chart did not close startup and remember it.");
        if (settingsPath != null && ViewerSettings.Load(settingsPath).RecentProjects.FirstOrDefault() != chart)
            throw new Exception("Recent chart did not persist across settings reload.");
        startup = true;
        string folder = Path.GetFullPath("Samples/EditorDemo");
        LoadFromStartup([folder]);
        if (loading == null || !loading.Wait(TimeSpan.FromSeconds(30)))
            throw new Exception("Startup folder load did not start or timed out.");
        Update();
        if (startup || Current.IsEmpty || preferences.RecentProjects[0] != folder)
            throw new Exception("Opening a song folder did not close startup and remember it.");
        if (settingsPath != null && ViewerSettings.Load(settingsPath).RecentProjects.FirstOrDefault() != folder)
            throw new Exception("Recent folder did not persist across settings reload.");
        UseSession(Session.Empty(), silent: true);
        startup = true;
        preferences.RecentProjects = [missing, folder, sample];
        Draw(1440, 940);
        void Click(float x, float y)
        {
            Handle(new Sdl.Event { Type = 0x401, Button = 1, X = x, Y = y });
            Draw(1440, 940);
            Handle(new Sdl.Event { Type = 0x402, Button = 1, X = x, Y = y });
        }
        // 界面为 1440×940 时，卡片矩形为 (240,125,960,690)，最近项目列表从 (575,283) 开始。
        Click(700, 300);
        if (loading != null || !startup) throw new Exception("Missing recent project started loading.");
        Click(700, 348);
        if (loading == null || !loading.Wait(TimeSpan.FromSeconds(30)))
            throw new Exception("Recent folder click did not start loading.");
        Update();
        if (startup || preferences.RecentProjects[0] != folder || Current.IsEmpty)
            throw new Exception("Recent folder did not open.");
        editorMode = false;
        ResetEditorForLoad();
        UseSession(Session.Empty(), silent: true);
        startup = true;
        preferences.RecentProjects = [missing, sample];
        Draw(1440, 940);
        Click(700, 348);
        if (loading == null) throw new Exception("Recent click did not use LoadPaths.");
        if (!loading.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Recent project load timed out.");
        Update();
        if (startup || editorMode || editor != null || Current.ProjectPath != sample || preferences.RecentProjects[0] != sample)
            throw new Exception("Recent project did not open in the viewer.");
        Draw(1440, 940);
        // 后面那段 Save As 覆盖的是编辑器，这里显式进一次编辑器——打开本身不再顺带进去。
        OpenEditor();
        if (!editorMode || editor == null) throw new Exception("Opening the editor after a recent load failed.");
        string saveDir = Path.Combine(Path.GetTempPath(), "kuroaki-startup-save-" + Guid.NewGuid().ToString("N"));
        var previousStorage = ProjectBackups.TestStorage.Value;
        ProjectBackups.TestStorage.Value = Path.Combine(saveDir, "user");
        try
        {
            if (preferences.UseLegacyProject) throw new Exception("New settings should default to lightweight SGV.");
            preferences.UseLegacyProject = true;
            string legacy = Path.Combine(saveDir, "author.sgv.json"), pack = Path.Combine(saveDir, "share.sgv");
            const string legacyEvent = "2,0,linear,1,1,cover1,-1", packEvent = "3,0,linear,1,1,cover2,-1";
            editor.ApplySource(editor.Vsm.Text.TrimEnd() + "\n" + legacyEvent + "\n", editor.Images.Text);
            SaveEditorAt(legacy);
            if (packageSave == null || !packageSave.Wait(TimeSpan.FromMinutes(2))) throw new TimeoutException();
            Update();
            var reopenedLegacy = new EditorDocument(Session.Load(legacy));
            if (editor.Dirty || editor.SavedProjectPath != legacy || !reopenedLegacy.Vsm.Text.Contains(legacyEvent))
                throw new Exception("Legacy save did not reopen the edited gimmick.");
            editor.ApplySource(editor.Vsm.Text + packEvent + "\n", editor.Images.Text);
            SaveEditorAt(pack, exportPack: true);
            if (packageSave == null || !packageSave.Wait(TimeSpan.FromMinutes(2))) throw new TimeoutException();
            Update();
            var packedEditor = new EditorDocument(Session.Load(pack));
            if (!editor.Dirty || editor.SavedProjectPath != legacy || Current.ProjectPath != legacy ||
                preferences.RecentProjects[0] != legacy || !packedEditor.Vsm.Text.Contains(packEvent) ||
                new EditorDocument(Session.Load(legacy)).Vsm.Text.Contains(packEvent))
                throw new Exception("SGV Pack did not isolate unsaved edits from the active legacy project.");
            preferences.UseLegacyProject = false;
            string saved = Path.Combine(saveDir, "new-project.sgv");
            editor.Mark(15);
            // 轻量包可能在首帧画完之前就已发布。测试线程持有进度锁，让后台停在 Collect，
            // 确保点击测试的是可取消阶段，而不是对已经提交的工程请求取消。
            lock (packageProgressLock)
            {
                SaveEditorAt(saved);
                Draw(1440, 940);
                Click(cancelPackageButton.X + 8, cancelPackageButton.Y + 8);
                if (packageCancellation?.IsCancellationRequested != true)
                    throw new Exception("Save status cancel control did not handle the click.");
            }
            if (packageSave == null || !SpinWait.SpinUntil(() => packageSave.IsCompleted, TimeSpan.FromSeconds(30)))
                throw new TimeoutException("SGV cancellation did not finish.");
            Update();
            if (!editor.Dirty || File.Exists(saved) || preferences.RecentProjects[0] == saved)
                throw new Exception("Cancelling SGV save discarded an edit or published a project.");
            var beforeSave = editor.Markers.ToArray();
            transport.Seek(.75);
            transport.SetPlaying(true);
            SaveEditorAt(saved);
            if (!transport.Playing || Busy || UiBlockingOverlayVisible)
                throw new Exception("SGV save paused playback or blocked the workspace.");
            Handle(new Sdl.Event { Type = 0x300, Scan = 8 }); // real editor E shortcut
            if (editor.Markers.Count != beforeSave.Length + 1)
                throw new Exception("SGV save swallowed an editor shortcut.");
            if (packageSave == null || !packageSave.Wait(TimeSpan.FromMinutes(2)))
                throw new TimeoutException("SGV save did not complete.");
            Update();
            if (!editor.Dirty || !Session.Load(saved).Project.EditorMarkers.SequenceEqual(beforeSave))
                throw new Exception("Published SGV was not the start snapshot, or later edit lost its dirty state.");
            editor.Undo();
            if (editor.Dirty) throw new Exception("Undo did not return to the saved snapshot.");
            editor.Redo();
            var expected = editor.Markers.ToArray();
            SaveEditorAt(saved);
            if (packageSave == null || !packageSave.Wait(TimeSpan.FromMinutes(2))) throw new TimeoutException();
            Update();
            if (editor.Dirty || !Session.Load(saved).Project.EditorMarkers.SequenceEqual(expected))
                throw new Exception("Second save did not publish edits made during the first save.");
            if (!File.Exists(saved) || preferences.RecentProjects[0] != saved)
                throw new Exception("Editor Save As did not add its project to recents: " + message);
            if (settingsPath != null && ViewerSettings.Load(settingsPath).RecentProjects.FirstOrDefault() != saved)
                throw new Exception("Editor Save As recent entry did not persist.");
            var expectedTitle = RecentSource.Title(sample);
            if (Current.ProjectPath != saved || expectedTitle != "Editor Demo / Original synthetic metronome @ ENCORE  LV.TEST" ||
                !SpinWait.SpinUntil(() => { Update(); return RecentTitle(saved) == expectedTitle; }, TimeSpan.FromSeconds(10)))
                throw new Exception("Saving did not bind the workspace and recent title to the SGV.");
            UseSession(Session.Empty(), silent: true);
            editorMode = false;
            ResetEditorForLoad();
            startup = true;
            LoadFromStartup([saved]);
            if (loading == null || !loading.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("SGV reopen timed out.");
            Update();
            if (Current.Project.Version != 2 || !Current.Project.Lightweight || Current.ProjectPath != saved || startup)
                throw new Exception("Welcome could not reopen the saved package.");
        }
        finally
        {
            ProjectBackups.TestStorage.Value = previousStorage;
            if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
        }
        Console.WriteLine("Startup overlay, chart/folder history, missing path, input blocking, recent load, viewer entry, editor entry, SGV save cancellation, Save As and package reopen passed.");
    }
}
