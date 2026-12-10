// 通过 SDL_RunApp 启动 iOS 预览，并协调 UIKit 文件选择与 SDL 帧回调。

using System.Runtime.InteropServices;
using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using KuroakiGimmick.Native;

namespace KuroakiGimmick.Mobile;

internal static class IosEntry
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int MainFunction(int argc, nint argv);
    static readonly MainFunction entry = Run;
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    static extern int SDL_RunApp(int argc, nint argv, MainFunction main, nint reserved);
    static UITextField? nameInput;
    static UIWindow? dialogWindow;
    static UIDocumentPickerViewController? documentPicker;
    static Host? host;
    static KuroakiGimmick.UI.Viewer? viewer;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void FrameCallback(nint userdata);
    // LIFETIME: 静态字段保持委托可达，使 SDL 在后续帧调用时能继续使用回调入口。
    static readonly FrameCallback frame = Frame;
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SDL_SetiOSAnimationCallback(nint window, int interval, FrameCallback? callback, nint userdata);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    static extern void SDL_SetiOSEventPump([MarshalAs(UnmanagedType.I1)] bool enabled);
    static int Main(string[] args)
    {
        NativeLibrary.SetDllImportResolver(typeof(KenomaGMK.Native.NoteMotion).Assembly,
            static (name, _, _) => name == "kenoma_native" ? NativeLibrary.GetMainProgramHandle() : 0);
        // 在 UIApplicationMain 之前注册：冷启动和运行中打开文件共用相同的 NSURL 处理逻辑。
        using var openProject = new NSString("KGOpenSGV");
        using var observer = NSNotificationCenter.DefaultCenter.AddObserver(openProject, notification =>
        {
            if (notification.Object is not NSUrl url || !url.IsFileUrl) return;
            bool scoped = url.StartAccessingSecurityScopedResource();
            MobilePlatform.ImportSharedProject(() =>
            {
                try
                {
                    string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    string batch = Directory.CreateDirectory(Path.Combine(documents, "Imports", Guid.NewGuid().ToString("N"))).FullName;
                    return CopySelection(url, batch, sharedProject: true);
                }
                finally { if (scoped) url.StopAccessingSecurityScopedResource(); }
            });
        });
        return SDL_RunApp(0, 0, entry, 0);
    }

    [ObjCRuntime.MonoPInvokeCallback(typeof(MainFunction))]
    static int Run(int argc, nint argv)
    {
        try
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string bundled = Path.Combine(NSBundle.MainBundle.BundlePath, "Assets");
            Directory.CreateDirectory(Path.Combine(root, "UserData"));
            Console.SetError(TextWriter.Synchronized(new StreamWriter(Path.Combine(root, "UserData", "mobile.log"), append: true) { AutoFlush = true }));
            Console.Error.WriteLine($"[{DateTimeOffset.Now:O}] iOS startup");
            MobilePlatform.Configure(root, bundled, Pick);
            MobilePlatform.StartFrameLoop = StartFrames;
            MobilePlatform.ShareProject = ShareProject;
            string installed = MobileAssetPack.Ready(bundled) ? bundled : Path.Combine(root, "Assets");
            if (!MobileAssetPack.Ready(installed))
            {
                if (InstallStartupAssets(root) is not { } imported) return 0;
                installed = imported;
            }
            MobilePlatform.Configure(root, installed, Pick);
            MobilePlatform.InstallShaders(installed);
            return Program.RunMobile(MobilePlatform.LaunchArguments());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            if (!Sdl.SDL_ShowSimpleMessageBox(0x10, "Kuroaki/Gimmick", ex.Message + "\n\nSee UserData/mobile.log for details.", 0))
                Console.Error.WriteLine("Startup message box: " + Sdl.Error);
            return 1;
        }
    }

    // SDL has not created the editor window yet. Drive UIKit while Files makes
    // a sandbox copy and while the worker validates/extracts the ZIP.
    static string? InstallStartupAssets(string root)
    {
        var presenter = DialogPresenter();
        using var status = new UILabel(presenter.View!.Bounds)
        {
            AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            TextAlignment = UITextAlignment.Center, Lines = 0, Text = "请选择素材 ZIP"
        };
        presenter.View.AddSubview(status);
        static void Pump() => NSRunLoop.Current.RunUntil(NSDate.FromTimeIntervalSinceNow(0.03));
        try
        {
            while (true)
            {
                using var picker = new UIDocumentPickerViewController([UTTypes.Zip], asCopy: true)
                {
                    AllowsMultipleSelection = false, ModalPresentationStyle = UIModalPresentationStyle.FullScreen
                };
                var selection = new TaskCompletionSource<NSUrl?>();
                picker.WasCancelled += (_, _) => selection.TrySetResult(null);
                picker.DidPickDocumentAtUrls += (_, e) => selection.TrySetResult(e.Urls.FirstOrDefault());
                presenter.PresentViewController(picker, true, null);
                while (!selection.Task.IsCompleted) Pump();
                var url = selection.Task.Result;
                if (url == null) return null;
                // UIKit dismisses the picker itself. Do not gate import on a
                // second DismissViewController completion that may never fire.
                try
                {
                    var path = url.Path ?? throw new IOException("所选文件没有本地路径。");
                    status.Text = "正在验证并安装素材包…";
                    Console.Error.WriteLine("Startup ZIP selected; installing sandbox copy.");
                    var install = Task.Run(() => MobileAssetPack.Install(path, root));
                    while (!install.IsCompleted) Pump();
                    return install.GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    status.Text = "素材安装失败：" + ex.Message;
                    while (presenter.PresentedViewController != null) Pump();
                    using var alert = UIAlertController.Create("素材安装失败", ex.Message, UIAlertControllerStyle.Alert);
                    bool? retry = null;
                    alert.AddAction(UIAlertAction.Create("重新选择", UIAlertActionStyle.Default, _ => retry = true));
                    alert.AddAction(UIAlertAction.Create("取消", UIAlertActionStyle.Cancel, _ => retry = false));
                    presenter.PresentViewController(alert, true, null);
                    while (retry == null || presenter.PresentedViewController != null) Pump();
                    if (retry == false) return null;
                }
            }
        }
        finally
        {
            status.RemoveFromSuperview();
            CloseDialogWindow();
        }
    }

    static void StartFrames(Host h, KuroakiGimmick.UI.Viewer v)
    {
        host = h;
        viewer = v;
        MobilePlatform.WatchLifecycle(v.PauseMobile);
        SDL_SetiOSEventPump(false);
        Sdl.Require(SDL_SetiOSAnimationCallback(h.Window, 1, frame, 0));
    }
    [ObjCRuntime.MonoPInvokeCallback(typeof(FrameCallback))]
    static void Frame(nint userdata)
    {
        try
        {
            if (viewer?.MobileFrame() != false) return;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
        }
        if (host != null) SDL_SetiOSAnimationCallback(host.Window, 1, null, 0);
        MobilePlatform.StopWatchingLifecycle();
        viewer?.Dispose();
        host?.Dispose();
        viewer = null;
        host = null;
    }
    static UIViewController DialogPresenter()
    {
        nint pointer = host == null ? 0 : Sdl.SDL_GetPointerProperty(Sdl.SDL_GetWindowProperties(host.Window), "SDL.window.uikit.window", 0);
        var scene = pointer == 0 ? null : ObjCRuntime.Runtime.GetNSObject<UIWindow>(pointer)?.WindowScene;
        scene ??= UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
            .FirstOrDefault(s => s.ActivationState == UISceneActivationState.ForegroundActive);
        var activeWindow = pointer == 0 ? scene?.Windows.FirstOrDefault(w => w.IsKeyWindow)
            : ObjCRuntime.Runtime.GetNSObject<UIWindow>(pointer);
        if (activeWindow?.RootViewController is { } existing)
        {
            while (existing.PresentedViewController is { } presented) existing = presented;
            return existing;
        }
        dialogWindow = scene == null ? new UIWindow(UIScreen.MainScreen.Bounds) : new UIWindow(scene);
        dialogWindow.Frame = scene?.CoordinateSpace.Bounds ?? UIScreen.MainScreen.Bounds;
        var controller = new UIViewController();
        controller.View!.BackgroundColor = UIColor.SystemBackground;
        dialogWindow.RootViewController = controller;
        dialogWindow.WindowLevel = UIWindowLevel.Normal;
        dialogWindow.MakeKeyAndVisible();
        return controller;
    }
    static void CloseDialogWindow()
    {
        // THREADING: 在 UIKit 主线程先关闭当前对话框，再调用完成回调；启动重试可能立即打开另一个选择器。
        if (dialogWindow != null)
        {
            dialogWindow.Hidden = true;
            dialogWindow.Dispose();
            dialogWindow = null;
        }
        nint pointer = host == null ? 0 : Sdl.SDL_GetPointerProperty(Sdl.SDL_GetWindowProperties(host.Window), "SDL.window.uikit.window", 0);
        if (pointer != 0) ObjCRuntime.Runtime.GetNSObject<UIWindow>(pointer)?.MakeKeyAndVisible();
    }

    /// <summary>把磁盘文件 URL 交给系统分享面板；iPad 上显式指定弹出框锚点。</summary>
    static void ShareProject(string path)
    {
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var presenter = DialogPresenter();
            var sheet = new UIActivityViewController([NSUrl.FromFilename(path)], null);
            if (sheet.PopoverPresentationController is { } popover && presenter.View is { } view)
            {
                popover.SourceView = view;
                popover.SourceRect = new CoreGraphics.CGRect(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1);
            }
            sheet.CompletionWithItemsHandler = (_, _, _, _) => CloseDialogWindow();
            presenter.PresentViewController(sheet, true, null);
        });
    }

    static void Pick(bool save, string? suggested, bool folder, Action<string[]> completion)
    {
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var presenter = DialogPresenter();
            if (save)
            {
                var alert = UIAlertController.Create("Save to Exports", "Files are available in Files → On My iPhone/iPad → Kuroaki/Gimmick → Exports.", UIAlertControllerStyle.Alert);
                alert.AddTextField(field =>
{
    nameInput = field;
    field.Text = Path.GetFileName(suggested ?? "project.sgv");
});
                alert.AddAction(UIAlertAction.Create("Cancel", UIAlertActionStyle.Cancel, _ =>
{
    nameInput = null;
    CloseDialogWindow();
    completion([]);
}));
                alert.AddAction(UIAlertAction.Create("Save", UIAlertActionStyle.Default, _ =>
                {
                    try
                    {
                        completion([MobilePlatform.SavePath(suggested, nameInput?.Text ?? "")]);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(ex);
                        completion([]);
                    }
                    finally
                    {
                        nameInput = null;
                        CloseDialogWindow();
                    }
                }));
                presenter.BeginInvokeOnMainThread(() => presenter.PresentViewController(alert, true, null));
                return;
            }
            var picker = new UIDocumentPickerViewController(
                new[] { folder ? UTTypes.Folder : UTTypes.Item }, asCopy: false)
            {
                AllowsMultipleSelection = !folder,
                ModalPresentationStyle = UIModalPresentationStyle.FullScreen
            };
            documentPicker = picker; // LIFETIME: 保持托管事件桥可达，直到选择器关闭。
            int completed = 0;
            void Finish(string[] values, string? error = null)
            {
                if (Interlocked.Exchange(ref completed, 1) != 0) return;
                UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                {
                    picker.DismissViewController(false, () =>
                    {
                        CloseDialogWindow();
                        documentPicker = null;
                        picker.Dispose();
                        if (error != null) Sdl.SDL_ShowSimpleMessageBox(0x10, "File import failed", error, host?.Window ?? 0);
                        completion(values);
                    });
                });
            }
            picker.WasCancelled += (_, _) => Finish([]);
            picker.DidPickDocumentAtUrls += (_, e) =>
            {
                var urls = e.Urls;
                Task.Run(() =>
                {
                    var paths = new List<string>();
                    try
                    {
                        string batch = Path.Combine(MobilePlatform.Root, "Imports", Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(batch);
                        foreach (var url in urls) paths.Add(CopySelection(url, batch));
                        for (int i = 0; i < paths.Count; i++)
                        {
                            if (Directory.Exists(paths[i])) MobilePlatform.InstallShaders(paths[i]);
                            paths[i] = MobilePlatform.ExpandImport(paths[i]);
                        }
                        Finish(paths.ToArray());
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(ex);
                        Finish([], ex.Message);
                    }
                });
            };
            presenter.BeginInvokeOnMainThread(() => presenter.PresentViewController(picker, true, null));
        });
    }
    static string CopySelection(NSUrl url, string batch, bool sharedProject = false)
    {
        bool scoped = !sharedProject && url.StartAccessingSecurityScopedResource();
        try
        {
            using var coordinator = new NSFileCoordinator();
            string? result = null;
            Exception? failure = null;
            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, readable =>
            {
                try
                {
                    string source = readable.Path ?? throw new IOException("The selected document has no file path.");
                    string name = Path.GetFileName(source.TrimEnd('/'));
                    if (string.IsNullOrEmpty(name) || name is "." or "..") throw new IOException("Invalid document name.");
                    if (sharedProject && (Directory.Exists(source) || !name.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Select an SGV project file.");
                    string target = Path.Combine(batch, name);
                    if (File.Exists(target) || Directory.Exists(target)) throw new IOException("Duplicate document name: " + name);
                    try
                    {
                        CopyLocal(source, target);
                    }
                    catch
                    {
                        if (Directory.Exists(target)) Directory.Delete(target, true);
                        else if (File.Exists(target)) File.Delete(target);
                        throw;
                    }
                    result = target;
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            if (failure != null) throw failure;
            if (error != null) throw new IOException(error.LocalizedDescription);
            return result ?? throw new IOException("Cannot read the selected document.");
        }
        finally
        {
            if (scoped) url.StopAccessingSecurityScopedResource();
        }
    }
    static void CopyLocal(string source, string target)
    {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Symbolic links cannot be imported: " + Path.GetFileName(source));
        if (Directory.Exists(source))
        {
            Directory.CreateDirectory(target);
            foreach (string child in Directory.EnumerateFileSystemEntries(source))
                CopyLocal(child, Path.Combine(target, Path.GetFileName(child)));
        }
        else File.Copy(source, target);
    }
}
