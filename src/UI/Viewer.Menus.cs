// 将原生菜单命令及启用状态连接到当前工作区。

using KuroakiGimmick.Native;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    bool menuRefreshQueued;

    void RequestNativeMenuRefresh()
    {
        if ((macMenu == null && windowsMenu == null) || menuRefreshQueued) return;
        menuRefreshQueued = true;
        actions.Enqueue(() =>
{
    menuRefreshQueued = false;
    InstallNativeMenu();
});
    }

    void InstallNativeMenu()
    {
        try
        {
            macMenu?.Dispose();
            macMenu = null;
            windowsMenu?.Dispose();
            windowsMenu = null;
            Action<MenuCommand, string?> callback = (command, path) =>
                actions.Enqueue(() => RunMenu(command, path));
            if (OperatingSystem.IsMacOS()) macMenu = new MacMenuBar(callback, RecentItems());
            else if (OperatingSystem.IsWindows()) windowsMenu = new WindowsMenuBar(host.Window, callback, RecentItems(), preferences.UiTheme);
            menuStateHash = int.MinValue;
            UpdateNativeMenuState();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            macMenu = null;
            windowsMenu = null;
            Console.Error.WriteLine("Native menu could not be installed: " + ex.Message);
        }
    }

    bool MenuEnabled(MenuCommand command)
    {
        bool dialogFree = !Busy && !dialogOpen && pendingDiscard == null && !modalActive && !InlineActive && draggedTrackKey == null;
        if (command == MenuCommand.Quit) return !dialogOpen && packageSave == null;
        if (command == MenuCommand.Welcome) return dialogFree && !ImageGestureActive;
        if (command is MenuCommand.OpenFile or MenuCommand.OpenFolder)
            return dialogFree && !ImageGestureActive && (!UiBlockingOverlayVisible || StartupVisible);
        if (command is MenuCommand.Settings or MenuCommand.QuickHelp or MenuCommand.Docs)
            return dialogFree && !ImageGestureActive && !WorkflowVisible && !ReferenceVisible;
        if (!dialogFree || UiBlockingOverlayVisible || ImageGestureActive || InlineActive) return false;
        return command switch
        {
            MenuCommand.Save or MenuCommand.SaveAs => !Current.IsEmpty && packageSave == null,
            MenuCommand.Reload or
                MenuCommand.ExportVideo or MenuCommand.InfoCard or MenuCommand.PlayPause or
                MenuCommand.StepBack or MenuCommand.StepForward or MenuCommand.JumpStart or
                MenuCommand.JumpEnd or MenuCommand.ToggleEditor or MenuCommand.Notes or
                MenuCommand.Effects or MenuCommand.GameUi => !Current.IsEmpty,
            MenuCommand.AttachFiles => true,
            MenuCommand.ExportChart => !Current.IsEmpty,
            MenuCommand.Cut or MenuCommand.Copy or MenuCommand.Paste or MenuCommand.Duplicate or
                MenuCommand.Delete or MenuCommand.AddMod or MenuCommand.Loop or MenuCommand.Follow => editorMode && editor != null,
            MenuCommand.Undo => editorMode && editor?.CanUndo == true,
            MenuCommand.Redo => editorMode && editor?.CanRedo == true,
            MenuCommand.RestoreHiddenPanels => DockingEnabled && workspaceManager.Current.Hidden.Count > 0,
            MenuCommand.Layout or MenuCommand.ResetLayout or MenuCommand.Fullscreen or MenuCommand.Quit => true,
            _ => false
        };
    }

    bool MenuChecked(MenuCommand command) => command switch
    {
        MenuCommand.ToggleEditor => editorMode,
        MenuCommand.Notes => notes,
        MenuCommand.Effects => effects,
        MenuCommand.GameUi => Current.Project.GameUiEnabled,
        MenuCommand.Fullscreen => full,
        MenuCommand.Loop => loopEnabled,
        MenuCommand.Follow => editorFollow,
        MenuCommand.PlayPause => transport.Playing,
        _ => false
    };

    void UpdateNativeMenuState()
    {
        if (macMenu == null && windowsMenu == null) return;
        var state = new HashCode();
        state.Add(Busy);
        state.Add(dialogOpen);
        state.Add(UiBlockingOverlayVisible);
        state.Add(ImageGestureActive);
        state.Add(InlineActive);
        state.Add(draggedTrackKey);
        state.Add(Current.IsEmpty);
        state.Add(editorMode);
        state.Add(packageSave != null);
        state.Add(editor?.CanUndo == true);
        state.Add(editor?.CanRedo == true);
        state.Add(notes);
        state.Add(effects);
        state.Add(Current.Project.GameUiEnabled);
        state.Add(full);
        state.Add(loopEnabled);
        state.Add(editorFollow);
        state.Add(transport.Playing);
        state.Add(workspaceManager.Current.Hidden.Count);
        int hash = state.ToHashCode();
        if (hash == menuStateHash) return;
        menuStateHash = hash;
        macMenu?.Update(MenuEnabled, MenuChecked);
        windowsMenu?.Update(MenuEnabled, MenuChecked);
    }

    void RunMenu(MenuCommand command, string? recentPath = null)
    {
        if (!MenuEnabled(command)) return;
        if (recentPath != null)
        {
            if (!File.Exists(recentPath) && !Directory.Exists(recentPath))
            {
                message = L.Get("Recent source is missing: ") + recentPath;
                return;
            }
            if (StartupVisible) LoadFromStartup([recentPath]);
            else LoadPaths([recentPath]);
            return;
        }
        switch (command)
        {
            case MenuCommand.OpenFile:
                if (StartupVisible) BeginStartupDialog();
                else ChooseOpen();
                break;
            case MenuCommand.OpenFolder:
                if (StartupVisible) BeginStartupDialog(folder: true);
                else Dialog(false, null, paths => LoadPaths(paths), folder: true);
                break;
            case MenuCommand.Welcome:
                if (settings)
                {
                    settings = false;
                    SaveSettings();
                }
                help = false;
                startup = true;
                startupTipVisible = false;
                click = held = false;
                break;
            case MenuCommand.AttachFiles:
                ChooseOpen(true);
                break;
            case MenuCommand.Reload:
                Reload();
                break;
            case MenuCommand.Save:
                SaveProject();
                break;
            case MenuCommand.SaveAs:
                SaveProject(true);
                break;
            case MenuCommand.ExportChart:
                OpenChartExport();
                break;
            case MenuCommand.ExportVideo:
                ChooseExport();
                break;
            case MenuCommand.InfoCard:
                OpenInfoCard();
                break;
            case MenuCommand.Quit:
                if (!GuardUnsaved(() => quit = true)) quit = true;
                break;
            case MenuCommand.Undo:
                editor!.Undo();
                layoutRevision = -1;
                break;
            case MenuCommand.Redo:
                editor!.Redo();
                layoutRevision = -1;
                break;
            case MenuCommand.Cut:
                CutSelection();
                break;
            case MenuCommand.Copy:
                CopySelection();
                break;
            case MenuCommand.Paste:
                PasteClipboard();
                break;
            case MenuCommand.Duplicate:
                DuplicateSelection();
                break;
            case MenuCommand.Delete:
                DeleteSelection();
                break;
            case MenuCommand.AddMod:
                AddMod();
                break;
            case MenuCommand.PlayPause:
                transport.SetPlaying(!transport.Playing);
                break;
            case MenuCommand.StepBack:
                transport.SetPlaying(false);
                transport.Step(-1.0 / fps);
                break;
            case MenuCommand.StepForward:
                transport.SetPlaying(false);
                transport.Step(1.0 / fps);
                break;
            case MenuCommand.JumpStart:
                transport.Seek(0);
                break;
            case MenuCommand.JumpEnd:
                transport.Seek(Current.Duration);
                break;
            case MenuCommand.Loop:
                loopEnabled = !loopEnabled;
                break;
            case MenuCommand.Follow:
                editorFollow = !editorFollow;
                break;
            case MenuCommand.ToggleEditor:
                ToggleWorkspace();
                break;
            case MenuCommand.Notes:
                notes = !notes;
                break;
            case MenuCommand.Effects:
                effects = !effects;
                break;
            case MenuCommand.GameUi:
                Current.Project.GameUiEnabled = !Current.Project.GameUiEnabled;
                break;
            case MenuCommand.Fullscreen:
                ToggleFull();
                break;
            case MenuCommand.Layout:
                OpenLayout();
                break;
            case MenuCommand.ResetLayout:
                ResetCurrentWorkspace();
                break;
            case MenuCommand.RestoreHiddenPanels:
                RestoreHiddenPanels();
                break;
            case MenuCommand.Settings:
                startup = false;
                OpenSettings();
                click = false;
                break;
            case MenuCommand.QuickHelp:
                startup = false;
                help = true;
                click = false;
                break;
            case MenuCommand.Docs:
                startup = false;
                OpenReference();
                break;
        }
        UpdateNativeMenuState();
    }

    /// <summary>验证 macOS 原生菜单的状态和命令路由。</summary>
    /// <exception cref="PlatformNotSupportedException">不在 macOS 上运行此菜单检查。</exception>
    public void SmokeMacMenu()
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Run this menu smoke on macOS.");
        string sample = Path.GetFullPath("Samples/EditorDemo/demo.sgv.json");
        // 菜单里的最近条目必须和欢迎页显示同一首歌：谱面文件名就是难度，菜单不该只显示 ENCORE.vsc。
        // 这条歌只用来核对标题，核对完立刻删掉；后面的点击断言用的仍是 sample。
        string song = Path.Combine(Path.GetTempPath(), "kuroaki-mac-menu-song-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(song);
        File.WriteAllText(Path.Combine(song, "ENCORE.vsc"), "0,3,0\n1000,0,0\n");
        File.WriteAllText(Path.Combine(song, "info.json"), """
        {"name":"Scarlet Death","artist":"lexycat","has_encore":true,
         "difficulty_display_4":"17","enc_data":{"audio_id":"music_chart_scarlet.ogg"}}
        """);
        try
        {
            preferences.RecentProjects = [sample, song];
            InstallNativeMenu();
            InstallNativeMenu();
            if (macMenu == null) throw new Exception("Native macOS menu was not created.");
            macMenu.AssertInstalled();
            if (macMenu.RecentLabelForTest(1) != "Scarlet Death / lexycat @ BACKSTAGE  LV.17")
                throw new Exception("Native recent menu did not show the song: " + macMenu.RecentLabelForTest(1));
        }
        finally
        {
            Directory.Delete(song, true);
        }
        preferences.RecentProjects = [sample];
        InstallNativeMenu();
        if (!macMenu.EnabledForTest(MenuCommand.OpenFile) || macMenu.EnabledForTest(MenuCommand.Undo))
            throw new Exception("Native menu context did not disable editor actions for an empty session.");
        startup = false;
        macMenu.InvokeForTest(MenuCommand.Welcome);
        Update();
        if (!startup) throw new Exception("Native Welcome menu action did not reach Viewer.");
        Draw(1440, 940);
        macMenu.InvokeRecentForTest(0);
        Update();
        if (loading is { } task)
        {
            if (!task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Native recent menu load timed out.");
            Update();
        }
        if (Current.ProjectPath != sample || startup || editorMode || editor != null)
            throw new Exception("Native recent menu action did not open the project in the viewer.");
        preferences.UiAnimations = false;
        Draw(1440, 940);
        Update();
        bool before = notes;
        macMenu.InvokeForTest(MenuCommand.Notes);
        Update();
        if (notes == before || macMenu.CheckedForTest(MenuCommand.Notes) != notes)
            throw new Exception("Native View menu did not toggle and check notes.");
        macMenu.InvokeForTest(MenuCommand.ExportChart);
        Update();
        if (workflow != "export") throw new Exception("Native File menu did not open chart export.");
        Console.WriteLine("Native macOS menu groups, direct recent open, View and export actions passed.");
    }

    /// <summary>验证 Windows 原生菜单的状态和命令路由。</summary>
    /// <exception cref="PlatformNotSupportedException">不在 Windows 上运行此菜单检查。</exception>
    public void SmokeWindowsMenu()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Run this menu smoke on Windows.");
        string sample = Path.GetFullPath("Samples/EditorDemo/demo.sgv.json");
        preferences.RecentProjects = [sample];
        InstallNativeMenu();
        if (windowsMenu == null) throw new Exception("Native Windows menu was not created.");
        windowsMenu.AssertInstalled();
        void Pump()
        {
            while (Sdl.SDL_PollEvent(out var e)) Handle(e);
            Update();
        }
        windowsMenu.PostForTest(MenuCommand.Welcome);
        for (int i = 0; i < 20 && !startup; i++)
        {
            Pump();
            Sdl.SDL_Delay(1);
        }
        if (!startup) throw new Exception("Win32 Welcome menu command did not reach Viewer.");
        windowsMenu.PostForTest(MenuCommand.OpenFile, 0);
        for (int i = 0; i < 20 && loading == null && Current.ProjectPath == null; i++)
        {
            Pump();
            Sdl.SDL_Delay(1);
        }
        if (loading is { } task)
        {
            if (!task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Win32 recent menu load timed out.");
            Pump();
        }
        if (Current.ProjectPath != sample || startup || editor == null)
            throw new Exception("Win32 recent menu did not open the project in Editor.");
        Console.WriteLine("Native Windows menu groups, Welcome and direct recent open passed.");
    }
}
