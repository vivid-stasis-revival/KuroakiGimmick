// 交互层状态协调器。加载结果通过主线程队列提交，GPU 操作只在窗口线程执行；设置、输入与绘制分文件维护。

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using KuroakiGimmick.Core;
using KuroakiGimmick.Graphics;
using KuroakiGimmick.Native;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    void SetUiLanguage(string language, bool persist = true)
    {
        preferences.UiLanguage = UiLanguage.Normalize(language);
        L.SetLanguage(preferences.UiLanguage);
        fonts.SetInterfaceLanguage(L.Language);
        RequestNativeMenuRefresh();
        // 切换语言后须重新测量已缓存的帮助与轨道标签。
        cachedHelpKey = manualCacheKey = referenceLayoutKey = "";
        layoutRevision = -1;
        message = L.Get("Interface language updated.");
        if (persist) SaveSettings();
        click = false;
    }

    /// <summary>把当前 project 的预览偏好写回设置文件。IO / 权限失败只提示不抛出，设置落盘失败不能打断交互。</summary>
    void SaveSettings()
    {
        if (!persistRecentProjects && settingsPath == null) return;
        try
        {
            if (DockingEnabled && workspaceWindows.TryCapture(workspaceWindows.Main, DockLayout.MainWindow) is { } mainBounds)
            {
                mainBounds.UiScale = LayoutOptions.UiScale;
                workspaceManager.RememberWindow(workspaceManager.Mode, mainBounds);
            }
            foreach (var (id, identity) in dockWindowIds)
                if (workspaceWindows.TryGet(id, out var window) && window != null &&
                    workspaceWindows.TryCapture(window, identity.Root) is { } bounds)
                    workspaceManager.RememberWindow(identity.Mode, bounds);
            if (DockingEnabled) workspaceManager.Save(LayoutOptions);
            preferences.Save(Current.Project, settingsPath);
            OptimizationEngineSettings.Apply(preferences);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = L.Get("Settings could not be saved: ") + ex.Message;
        }
    }

    string SuggestedExportPath(string kind, string filename)
    {
        string directory = preferences.ExportDirectory(kind);
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, filename);
    }

    void RememberExportDestination(string kind, string path)
    {
        preferences.RememberExportDestination(kind, path);
        try
        {
            preferences.Persist(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = L.Get("Settings could not be saved: ") + ex.Message;
        }
    }

    // 设置页导航仅影响界面，切换页面不重建当前 Session。
    string settingsSection = "general";

    void DrawSettings(int width, int height)
    {
        settingsInput = true;
        try
        {
            // 与视口边缘保留间距，使小窗口中单页设置仍可操作。
            float pw = MathF.Min(1230, width - 24);
            float ph = MathF.Min(840, height - 24);
            var r = new Rect((width - pw) / 2, (height - ph) / 2 + (1 - settingsAlpha) * 10, pw, ph);
            Canvas.Fill(new(0, 0, width, height), Color.Hex(0, .83f));
            Canvas.Fill(r, panel);
            Canvas.Border(r, soft);
            Text(L.Get("KUROAKI / SETTINGS"), r.X + 22, r.Y + 20, 21, white, true);
            Text(L.Get("Applied immediately. Saved for the next launch."), r.X + 22, r.Y + 54, 12, muted, max: r.W - 44);

            float navX = r.X + 14, navY = r.Y + 90, navW = 164;
            (string Key, string Name)[] entries =
            [
                ("general", "General"), ("audio", "Audio & Sync"),
                ("display", "Video"), ("editor", "Editor"), ("vsui", "VS UI"),
                ("performance", "Performance"), ("export", "Export"), ("workspace", "Workspace"),
                ("compatibility", "Compatibility")
            ];
            float navStep = MathF.Min(53, (r.H - 154) / entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                var item = entries[i];
                if (Button(L.Get(item.Name), new(navX, navY + i * navStep, navW, MathF.Min(43, navStep - 4)),
                    active: settingsSection == item.Key, key: "settings-nav:" + item.Key))
                    settingsSection = item.Key;
            }

            float x = navX + navW + 14;
            float y = r.Y + 90;
            float w = r.X + r.W - 14 - x;
            float bottom = r.Y + r.H - 70;
            bool dashboard = settingsSection == "general" && w >= 800 && bottom - y >= 664;
            if (dashboard)
            {
                float gap = 12;
                float leftW = MathF.Floor((w - gap) * .52f);
                float rightW = w - gap - leftW;
                float rx = x + leftW + gap;
                DrawSettingsInterface(new(x, y, leftW, 190));
                DrawSettingsAudio(new(rx, y, rightW, 190));
                DrawSettingsDisplay(new(x, y + 202, leftW, 124));
                DrawSettingsWorkflow(new(rx, y + 202, rightW, 124));
                DrawSettingsVsUi(new(x, y + 338, leftW, 210));
                DrawSettingsPerformance(new(rx, y + 338, rightW, 326), compact: true);
                DrawSettingsExport(new(x, y + 560, leftW, 104));
            }
            else
            {
                // 侧栏切换实际设置页；小窗口只显示当前面板，避免多列仪表盘被裁掉。
                var focus = new Rect(x, y, w, MathF.Max(310, bottom - y - 4));
                switch (settingsSection)
                {
                    case "audio":
                        DrawSettingsAudio(focus);
                        break;
                    case "display":
                        DrawSettingsDisplay(new(x, y, w, 190));
                        DrawSettingsWorkflow(new(x, y + 202, w, 135));
                        break;
                    case "editor":
                        DrawSettingsEditor(focus);
                        break;
                    case "vsui":
                        DrawSettingsVsUi(focus);
                        break;
                    case "performance":
                        DrawSettingsPerformance(focus, compact: focus.H < 430);
                        break;
                    case "export":
                        DrawSettingsExport(focus);
                        break;
                    case "compatibility":
                        DrawSettingsCompatibility(focus);
                        break;
                    case "workspace":
                        DrawSettingsWorkspace(focus);
                        break;
                    default:
                        DrawSettingsInterface(focus);
                        break;
                }
            }

            Divider(x, r.Y + r.H - 63, w);
            if (Button(L.Get("RESET DEFAULTS"), new(x, r.Y + r.H - 50, 190, 32), key: "settings-reset"))
            {
                var p = Current.Project;
                SetDockingEnabled(false);
                SelectHitSound("", false);
                preferences.HitSoundVolume = 1;
                preferences.HitSoundHoldTicks = true;
                preferences.LaneBeamOpacity = 0;
                preferences.EnhanceAuto = false;
                preferences.Draw74Proxy = FrameBinding.DefaultDraw74Proxy;
                preferences.ApplyFeedback(p);
                preferences.UiAnimations = true;
                preferences.ModalValueEditor = false;
                preferences.GroupGimmickTracks = true;
                ResetGimmickTracks();
                layoutRevision = -1;
                preferences.ShowExpandedGimmickSummary = false;
                preferences.SplitOverlappingTimelineClips = false;
                preferences.UnlimitedChartSize = false;
                preferences.AlwaysFollow = false;
                preferences.ExtremeProjectCompression = false;
                preferences.UseLegacyProject = false;
                preferences.OverwriteExports = false;
                preferences.VideoRenderWorkers = ExportOptions.MaxRenderWorkers;
                preferences.StackLimit = true;
                preferences.StackLimitLayers = ViewerSettings.DefaultStackLayers;
                preferences.PutImageGimmickIntoAssetsFolder = false;
                preferences.UiTheme = "Nekomiya";
                preferences.CardWidth = new ViewerSettings().CardWidth;
                SetUiLanguage(UiLanguage.Auto, persist: false);
                new ViewerSettings().Apply(p);
                audioMuted = false;
                transport.SetVolume(p.PreviewVolume);
                transport.SetDelay(p.AudioDelayMs);
                SaveSettings();
            }
            if (Button(L.Get("DONE"), new(r.X + r.W - 178, r.Y + r.H - 50, 158, 32), primary: true, key: "settings-done"))
            {
                settings = false;
                SaveSettings();
            }
        }
        finally
        {
            settingsInput = false;
        }
    }
}
