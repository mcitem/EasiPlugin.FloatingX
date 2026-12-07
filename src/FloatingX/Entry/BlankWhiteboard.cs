using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Cvte.Composition;
using Cvte.EasiNote;
using Cvte.EasiNote.Business;
using Cvte.EasiNote.Business.Courseware.Cloud;
using Cvte.EasiNote.Business.Courseware.Cloud.Models;
using Cvte.EasiNote.Business.DuplexInstance.Server;
using Cvte.EasiNote.Business.DuplexInstance.TransferDataObject;
using Cvte.EasiNote.CoursewareStorage;
using Cvte.EasiNote.CoursewareStorage.Models.Common;
using Cvte.EasiNote.UI;
using Cvte.EasiNote.UI.Styles;
using Cvte.GurnetUI.Controls;
using Cvte.IO;
using Cvte.Paint;
using Cvte.Paint.Framework;
using Cvte.Windows.Native;
using static FloatingX.WindowEvents;

namespace FloatingX;

internal sealed class BlankWhiteboard
{
    private const string RecentCoursewareTitle = "最近课件授课";
    private const string BlankWhiteboardTitle = "空白白板授课";
    private bool _opening;
    private string? _blankFilePath;

    internal static BlankWhiteboard Register()
    {
        var entry = new BlankWhiteboard();
        DesktopToolbar.SettingsRequested += () =>
        {
            if (SettingsBackdrop.ActivateIfOpen())
            {
                return;
            }

            var owner = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(window => ApplicationTabWindow.GetExtendedTitleBarArea(window) != null)
                ?? (DesktopLauncher.StandaloneOwner is { } standalone &&
                    Application.Current.Windows.OfType<Window>().Contains(standalone)
                        ? standalone
                        : null);
            if (owner != null)
            {
                if (!owner.IsVisible) owner.Show();
                if (owner.WindowState == WindowState.Minimized) owner.WindowState = WindowState.Normal;
                owner.Activate();
            }

            entry.ShowSettings(owner);
        };
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => entry.AddWindowButtons((Window)sender)));
        foreach (Window window in Application.Current.Windows)
        {
            entry.AddWindowButtons(window);
        }
        return entry;
    }

    private void AddWindowButtons(Window window)
    {
        try
        {
            DesktopLauncher.AddLoginButton(window, ShowSettings);
            AddTitleBarButton(window);
        }
        catch (Exception ex)
        {
            Log.Error("向宿主窗口添加悬浮窗入口按钮失败", ex);
        }
    }

    private void AddTitleBarButton(Window window)
    {
        if (ApplicationTabWindow.GetExtendedTitleBarArea(window) is not StackPanel area ||
            area.Children.OfType<StackPanel>().FirstOrDefault(panel => panel.Name == "IconsStackPanel") is not { } icons ||
            icons.Children.OfType<IconButton>().Any(button => AutomationProperties.GetAutomationId(button) == DesktopLauncher.ButtonId) ||
            window.TryFindResource("Style.IconButton.System") is not Style style)
        {
            return;
        }

        icons.Children.Add(DesktopLauncher.CreateButton(window, style, () => ShowSettings(window)));
    }

    private void ShowSettings(Window? owner)
    {
        SettingsBackdrop.ShowModal(owner);
    }

    internal static bool CanOpenRecentCourseware(Window? owner = null) =>
        EN.Account?.IsAuth == true &&
        owner is not (LoginWindow or IWBLoginWindow);

    internal async Task OpenAsync(Window owner, Action? onOpened = null)
    {
        if (_opening)
        {
            return;
        }

        _opening = true;
        FloatingSettings.ReloadIfChanged();
        bool preferRecent = FloatingSettings.Current.PreferRecentCourseware && CanOpenRecentCourseware(owner);
        try
        {
            if (preferRecent)
            {
                LocalCoursewareEntry? recent = await FindRecentCoursewareAsync();
                if (recent != null)
                {
                    try
                    {
                        var result = await CloudCoursewareOpenProvider.OpenCoursewareByShell(
                            localId: recent.LocalId,
                            remoteId: string.IsNullOrWhiteSpace(recent.RemoteId) ? null : recent.RemoteId,
                            isDisplay: true);
                        if (result.IsSuccess)
                        {
                            await ActivateAsync(result.ClientInfo, owner, onOpened);
                            return;
                        }

                        Log.Warn("希沃未能打开最近课件，将改为打开空白课件。");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn($"打开最近课件失败，将改为打开空白课件：{ex}");
                    }
                }
            }

            if (_blankFilePath == null || !File.Exists(_blankFilePath))
            {
                _blankFilePath = await Task.Run(CreateBlankCourseware);
            }

            var fallback = await CloudCoursewareOpenProvider.ActiveOrNewDisplay(
                new LocalCoursewareOpenArgument { FilePath = _blankFilePath });
            if (!fallback.IsRequestSuccess)
            {
                throw new InvalidOperationException("希沃未能打开空白课件。");
            }

            await ActivateAsync(fallback.ClientInfo, owner, onOpened);
        }
        catch (Exception ex)
        {
            string title = preferRecent ? RecentCoursewareTitle : BlankWhiteboardTitle;
            string message = preferRecent ? "无法打开最近课件，请稍后重试。" : "无法打开空白白板，请稍后重试。";
            Log.Error(preferRecent ? "打开最近课件失败" : "打开空白白板失败", ex);
            if (owner.IsVisible)
            {
                MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _opening = false;
        }
    }

    private static async Task<LocalCoursewareEntry?> FindRecentCoursewareAsync()
    {
        try
        {
            var cache = await Container.Current.GetAsync<ICoursewareCache>().ConfigureAwait(false);
            var root = await cache.GetCoursewareEntriesAsync(string.Empty).ConfigureAwait(false);
            LocalCoursewareEntry? recentRoot = root
                .Where(IsOpenableCourseware)
                .OrderByDescending(item => item.UpdateTime)
                .FirstOrDefault();
            if (recentRoot != null)
            {
                return recentRoot;
            }

            var recent = await cache.GetRecentCoursewareAsync().ConfigureAwait(false);
            return recent
                .Where(item => !string.IsNullOrWhiteSpace(item.ParentId))
                .Where(IsOpenableCourseware)
                .OrderByDescending(item => item.UpdateTime)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            Log.Warn($"读取最近课件失败，将改为打开空白课件：{ex}");
            return null;
        }
    }

    private static bool IsOpenableCourseware(LocalCoursewareEntry item) =>
        !item.IsGroup &&
        !item.IsDeleted &&
        !string.IsNullOrWhiteSpace(item.LocalId);

    private static string CreateBlankCourseware()
    {
        const double width = 1280;
        const double height = 720;
        string slideId = Guid.NewGuid().ToString("N");
        var model = new DocumentStorageModel
        {
            Board = new BoardSaveInfo { SlideWidth = width, SlideHeight = height, SlideIds = new[] { slideId } },
            Slides = new[] { new SlideSaveInfo { Id = slideId, Width = width, Height = height } }
        };

        string directory = Path.Combine(
            EN.Path.TempFolder, "EasiPlugin.FloatingX", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "空白白板.enbx");
        EasiNoteDocumentStorage.CreateEnbxStorage().SaveAs(model, path);
        return path;
    }

    private static async Task ActivateAsync(ClientInfo? client, Window owner, Action? onOpened)
    {
        if (client == null)
        {
            onOpened?.Invoke();
            return;
        }

        if (onOpened != null)
        {
            // 登录窗口已最小化。在桌面工具栏上的用户点击仍可授权目标 Shell 的同时，为目标 Shell 授权。
            Win32.User32.AllowSetForegroundWindow((uint)client.ProcessId);
            onOpened();
            await ActivateDisplayAsync(client, requestDisplay: true);
        }
        else if (owner.IsActive)
        {
            await ActivateDisplayAsync(client, owner);
        }
    }

    private static async Task ActivateDisplayAsync(ClientInfo client, Window? owner = null, bool requestDisplay = false)
    {
        using var shell = Process.GetProcessById(client.ProcessId);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void TryActivate()
        {
            if (completed.Task.IsCompleted)
            {
                return;
            }

            try
            {
                if (owner?.IsActive == false || shell.HasExited)
                {
                    completed.TrySetResult();
                    return;
                }

                if (requestDisplay && !string.IsNullOrEmpty(client.DocumentId) && client.Mode == AppMode.Display)
                {
                    requestDisplay = false;
                    ServerProxy.Instance.Notify(client, "ActiveClient", new ShellActiveClientDto
                    {
                        RequestAppMode = AppMode.Display,
                        IsSetTopModeOnce = true
                    });
                }

                if (!requestDisplay)
                {
                    shell.Refresh();
                    IntPtr handle = shell.MainWindowHandle;
                    if (handle != IntPtr.Zero && Win32.User32.SetForegroundWindow(handle))
                    {
                        completed.TrySetResult();
                    }
                }
            }
            catch (Exception ex)
            {
                completed.TrySetException(ex);
            }
        }

        void OnFinished(object? sender, EventArgs args) => completed.TrySetResult();

        WinEventCallback windowChanged = (_, _, window, objectId, childId, _, _) =>
        {
            if (window != IntPtr.Zero && objectId == 0 && childId == 0)
            {
                TryActivate();
            }
        };
        IntPtr hook = SetWinEventHook(ObjectShow, ObjectShow, IntPtr.Zero,
            windowChanged, (uint)client.ProcessId, 0, 0);
        // 已有 Shell 可能在课件加载后更新标题，同时保持窗口可见。
        IntPtr titleHook = SetWinEventHook(ObjectNameChange, ObjectNameChange, IntPtr.Zero,
            windowChanged, (uint)client.ProcessId, 0, 0);
        try
        {
            shell.Exited += OnFinished;
            shell.EnableRaisingEvents = true;
            if (owner != null)
            {
                owner.Deactivated += OnFinished;
            }

            // 先注册事件，再检查窗口，覆盖监听建立前已经显示的情况。
            TryActivate();
            try
            {
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(4));
            }
            catch (TimeoutException)
            {
                TryActivate();
                if (completed.Task.IsCompleted)
                {
                    await completed.Task;
                }
                else
                {
                    Log.Warn("等待最近课件授课窗口激活超时。");
                }
            }
        }
        finally
        {
            if (owner != null)
            {
                owner.Deactivated -= OnFinished;
            }

            shell.Exited -= OnFinished;
            if (hook != IntPtr.Zero)
            {
                UnhookWinEvent(hook);
            }
            if (titleHook != IntPtr.Zero)
            {
                UnhookWinEvent(titleHook);
            }

            GC.KeepAlive(windowChanged);
        }
    }

}
