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
    /// <summary>
    /// 走真实 SDL 事件与真实绘制路径的界面自测，失败即抛异常。关闭 UI 动画后一帧就是最终布局，
    /// 因此单帧截图不会拍到入场过程中的半透明状态；有限 tween 的数学由独立的 CPU 测试覆盖。
    /// </summary>
    public void SmokeUi()
    {
        SmokeSharedImageExport();
#if !KG_MOBILE && !KG_SWITCH
        SmokeChartSizeWarningUi();
#endif
        // 检查的是稳定后的命中矩形。有限过渡的数学由独立的 CPU 测试覆盖。
        preferences.UiAnimations = false;
        // 下面的合成坐标都基于未经缩放的 1440x940 测试画布。
        preferences.Workspace = new WorkspaceLayout { FollowDisplayScale = false, UiScale = 1 };
        ResetDockWorkspaces();
        SmokeNoteSettings();
        // 即时校准不能重建会话、暂停播放或丢掉正在编辑的文档。
        var timingSession = Current;
        var timingEditor = editor;
        var probeEditor = new KuroakiGimmick.Core.Editing.EditorDocument(Current);
        editor = probeEditor;
        double originalScroll = Current.Project.ScrollSpeed, originalOffset = Current.Project.TimelineOffsetMs;
        double originalPosition = transport.Position;
        bool originalPlaying = transport.Playing;
        transport.SetPlaying(true);
        try
        {
            SetNoteSpeed(20.1);
            if (Current.Project.NoteSpeed != 20 || Current.Timeline.Scroll != 5)
                throw new Exception("Game note speed upper bound/conversion failed.");
            SetNoteSpeed(.9);
            if (Current.Project.NoteSpeed != 1 || Math.Abs(Current.Timeline.Scroll - 1.2) > 1e-9)
                throw new Exception("Game note speed lower bound/conversion failed.");
            SetTimelineOffset(125);
            if (Current.ScenePresentationTime(2) != 1.875)
                throw new Exception("Live timeline offset was not applied.");
            if (probeEditor.Project.NoteSpeed != 1 || probeEditor.Project.TimelineOffsetMs != 125)
                throw new Exception("Live timing settings were not retained in the saved/exported editor project.");
            if (!ReferenceEquals(Current, timingSession) || !ReferenceEquals(editor, probeEditor)
                || loading != null || !transport.Playing)
                throw new Exception("Live timing adjustment interrupted playback or editing.");
        }
        finally
        {
            Current.Project.ScrollSpeed = originalScroll;
            Current.Timeline.SetScrollSpeed(originalScroll);
            Current.Project.TimelineOffsetMs = originalOffset;
            editor = timingEditor;
            transport.SetPlaying(originalPlaying);
            transport.Seek(originalPosition);
        }
        bool before = notes;
        // scancode 17 = N：切换音符显示，再按一次还原。
        Handle(new()
        {
            Type = 0x300,
            Scan = 17
        });
        if (notes == before)
        {
            throw new Exception("N shortcut failed.");
        }
        Handle(new()
        {
            Type = 0x300,
            Scan = 17
        });
        // M 仅临时静音，不应改写 PreviewVolume；恢复时使用原值而非固定 80%。
        double savedVolume = Current.Project.PreviewVolume;
        SetVolume(.23);
        effectiveVolumeDirty = false;
        Handle(new() { Type = 0x300, Scan = 16 });
        if (!audioMuted || Math.Abs(transport.Volume) > 1e-9 || Math.Abs(Current.Project.PreviewVolume - .23) > 1e-9)
            throw new Exception("Mute changed the configured preview volume.");
        Handle(new() { Type = 0x300, Scan = 16 });
        if (audioMuted || Math.Abs(transport.Volume - .23) > 1e-9 || Math.Abs(Current.Project.PreviewVolume - .23) > 1e-9)
            throw new Exception("Unmute did not restore the configured preview volume.");
        SetVolume(savedVolume);
        effectiveVolumeDirty = false;
        // 核对 6.2.2.2 NoteModsY：velocity 乘完整滚动项；其他运动项为零时，倍率翻倍会使相对判定线 144 的位移也翻倍。
        double velocity1 = NoteMovement.YFromScroll(1000, 0, 0, 2, NoteMovement.ScrollMultiplier(3, 1, 1), 0);
        double velocity2 = NoteMovement.YFromScroll(1000, 0, 0, 2, NoteMovement.ScrollMultiplier(3, 1, 2), 0);
        if (Math.Abs((144 - velocity2) - 2 * (144 - velocity1)) > 1e-9)
            throw new Exception("Velocity scroll parity failed.");
        SetTime(4);
        // scancode 79 = 右方向键：无 Shift 时步进正好一帧 = 1/fps 秒。
        Handle(new()
        {
            Type = 0x300,
            Scan = 79
        });
        if (Math.Abs(transport.Position - (4 + 1.0 / fps)) > 1e-6)
        {
            throw new Exception("Frame-step failed.");
        }
        // scancode 12 = I：把导出 IN 标记设在当前播放位置。
        Handle(new()
        {
            Type = 0x300,
            Scan = 12
        });
        if (Math.Abs(rangeIn - transport.Position) > 1e-6)
        {
            throw new Exception("Export in marker failed.");
        }
        // scancode 11 = H 打开快捷键卡片，41 = Esc 关闭。
        Handle(new()
        {
            Type = 0x300,
            Scan = 11
        });
        Draw(1440, 940);
        if (!help)
        {
            throw new Exception("Help toggle failed.");
        }
        Handle(new()
        {
            Type = 0x300,
            Scan = 41
        });
        SetTime(45);
        Draw(1440, 940);
        // 剧情轨要排在设置面板那一段之前：它自带完整的开关编辑器流程，而下面几条断言靠的是查看器自己的布局。
        SmokeEpisodeUi();
        editorMode = false;
        Draw(1440, 940);
        // 拖放测试先完成自己的编辑工作流，再检查设置。
        SmokeShatterDrop();
        Draw(1440, 940);
        // 从 editor 的实际设置按钮进入；改变设置必须经过 DrawSettings 消费鼠标点击。
        // 回归检查：展开 Proxy 后，设置和滚动提示必须随内容向下移动，
        // 避免覆盖 16 个 proxy 按钮（v6/v7 侧栏问题）。
        foreach (bool windows in new[] { false, true })
        {
            float collapsed = EditorToolsSettingsOffset(false, windows);
            float expanded = EditorToolsSettingsOffset(true, windows);
            if (Math.Abs(expanded - collapsed - ProxySidebarExpandedHeight) > .001f ||
                expanded < ProxySidebarExpandedHeight + (windows ? 520 : 348) ||
                EditorToolsContentHeight(true, windows) < expanded + 52)
                throw new Exception("Expanded proxy sidebar overlaps Settings or clips its footer.");
        }
        OpenEditor();
        imageSources = textSources = false;
        editorSourceScroll = 10000;
        Draw(1440, 940);
        int settingsY = (int)(editorSourceRect.Y + 35 - editorSourceScroll +
            EditorToolsSettingsOffset(proxyPanelExpanded, windowToolsExpanded) + 14);
        Handle(new() { Type = 0x401, Button = 1, X = 80, Y = settingsY });
        Draw(1440, 940);
        Handle(new() { Type = 0x402, Button = 1 });
        Draw(1440, 940);
        if (!settings) throw new Exception("Editor settings button did not open settings.");
        int savedAlignment = Current.Project.NoteAlignment;
        Current.Project.NoteAlignment = 0;
        Handle(new() { Type = 0x401, Button = 1, X = 690, Y = 292 });
        Draw(1440, 940);
        Handle(new() { Type = 0x402, Button = 1 });
        Draw(1440, 940);
        if (Current.Project.NoteAlignment != 1) throw new Exception("Editor settings panel did not consume its button click.");
        settings = false;
        Current.Project.NoteAlignment = savedAlignment;
        editorMode = false;
        Draw(1440, 940);
        if (Current.GameUi.Data?.Fonts.ContainsKey(ViewerSettings.MonacoFont) == true)
        {
            string saved = Current.Project.GameUiFont;
            var session = Current;
            OpenSettings();
            // (690, 247) 命中新布局的 MONACO 按钮。新布局以面板坐标贴边定位。
            Handle(new()
            {
                Type = 0x401,
                Button = 1,
                X = 690,
                Y = 247
            });
            Draw(1440, 940);
            Handle(new()
            {
                Type = 0x402,
                Button = 1
            });
            Draw(1440, 940);
            // ReferenceEquals 是关键断言：改字体只能改当前会话的 project，不得重新解析谱面、换出 Session。
            if (Current.Project.GameUiFont != ViewerSettings.MonacoFont || !ReferenceEquals(Current, session))
            {
                throw new Exception("Monaco setting did not switch in the current session.");
            }
            // (530, 247) 命中同一行的 DEFAULT 按钮。
            Handle(new()
            {
                Type = 0x401,
                Button = 1,
                X = 530,
                Y = 247
            });
            Draw(1440, 940);
            Handle(new()
            {
                Type = 0x402,
                Button = 1
            });
            Draw(1440, 940);
            if (Current.Project.GameUiFont != ViewerSettings.DefaultFont)
            {
                throw new Exception("Default font setting did not restore.");
            }
            // 复位为进入自测前的状态，供后续自测继续复用同一个 Viewer。
            settings = false;
            Current.Project.GameUiFont = saved;
        }
        // 调用真实 F1 渲染器，覆盖默认页未标注语言的代码块。仅检查排版曾漏掉此路径读取的元数据。
        OpenReferenceForTest("kg-guide:00");
        Draw(1440, 940);
        if (!referenceOpen || !referencePage.Items.Any(item => item.Kind == "code" && item.Anchor == ""))
            throw new Exception("Default reference page did not render its unlabelled code block.");
        referenceBodyScroll = referenceBodyMax;
        Draw(1440, 940);
        OpenReferenceForTest("kg-official:obj_astellion_gimmick");
        Draw(1440, 940);
        if (!referencePage.Items.Any(item => item.Kind == "table-row"))
            throw new Exception("Official reference index did not render its Markdown table.");
        CloseReference();
        Draw(1440, 940);
        SmokeImageCanvasCoordinates();
        SmokeTouchUi();
    }
}

