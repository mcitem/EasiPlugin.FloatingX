using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Cvte.Composition;
using Cvte.EasiNote;
using Cvte.EasiNote.DesktopModes;
using Cvte.EasiNote.UI;
using Cvte.EasiNote.UI.DesktopMode;
using Cvte.GurnetUI.Controls;
using Cvte.IO;
using Cvte.Windows.Input;

namespace FloatingX;

internal static class DesktopLauncher
{
    internal const string ButtonId = "EasiPlugin.FloatingX.OpenDesktop";
    private const string Title = "打开悬浮窗";
    private static readonly Geometry MinimizeIcon = CreateMinimizeIcon();
    private static Window? _owner;
    private static WindowState _ownerState;
    private static IDesktopModeProvider? _provider;
    private static int _opening;

    internal static bool IsStandalone => _owner != null;
    internal static Window? StandaloneOwner => _owner;

    internal static void StopForWhiteboard(Window owner)
    {
        if (ReferenceEquals(_owner, owner))
        {
            try
            {
                _provider?.Stop();
            }
            catch (Exception ex)
            {
                Log.Error("停止独立悬浮窗模式失败", ex);
            }
        }
    }

    internal static void AddLoginButton(Window window, Action<Window>? openSettings = null)
    {
        if (!window.IsLoaded || window is not (LoginWindow or IWBLoginWindow) ||
            window.FindName("CloseButton") is not IconButton close ||
            close.Parent is not Panel panel ||
            panel.Children.OfType<IconButton>().Any(button => AutomationProperties.GetAutomationId(button) == ButtonId))
        {
            return;
        }

        var button = CreateButton(window, window.TryFindResource("Style.IconButton.System") as Style,
            openSettings != null ? () => openSettings(window) : null);
        button.Width = close.ActualWidth;
        button.Height = close.ActualHeight;
        if (panel is Grid)
        {
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.VerticalAlignment = VerticalAlignment.Top;
            button.Margin = new Thickness(0, close.Margin.Top, close.Margin.Right + close.ActualWidth, 0);
            Panel.SetZIndex(button, 1);
        }
        var firstSystemButton = window.FindName("MinimizeButton") is IconButton minimize &&
            ReferenceEquals(minimize.Parent, panel) ? minimize : close;
        panel.Children.Insert(panel.Children.IndexOf(firstSystemButton), button);
    }

    internal static IconButton CreateButton(Window owner, Style? style, Action? openSettings = null)
    {
        string title = openSettings != null ? "打开悬浮窗（右键或长按打开设置）" : Title;
        var button = new IconButton
        {
            Data = MinimizeIcon,
            ImageWidth = 16,
            ImageHeight = 16,
            ImageStretch = Stretch.None,
            ToolTip = title,
            Command = new DelegateCommand(() => _ = OpenAsync(owner))
        };
        if (style != null) button.Style = style;
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        AutomationProperties.SetName(button, Title);
        AutomationProperties.SetAutomationId(button, ButtonId);
        if (openSettings != null)
        {
            SettingsGestureHelper.Attach(button, () => owner, _ => openSettings(), installCommandGuard: true);
        }
        return button;
    }

    private static Geometry CreateMinimizeIcon()
    {
        // 标题栏会在 16×16 画布中按原始尺寸绘制填充路径。
        var path = Geometry.Parse("M14,10 L21,3 M20,10 H14 V4 M3,21 L10,14 M4,14 H10 V20");
        var stroke = new Pen(Brushes.Black, 2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var icon = path.GetWidenedPathGeometry(stroke);
        icon.Transform = new ScaleTransform(16d / 24, 16d / 24);
        icon.Freeze();
        return icon;
    }

    private static async Task OpenAsync(Window owner)
    {
        if (Interlocked.CompareExchange(ref _opening, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var provider = _provider ??= await Container.Current.GetAsync<IDesktopModeProvider>().ConfigureAwait(false);
            await owner.Dispatcher.InvokeAsync(() => OpenOnUiThread(owner, provider));
        }
        catch (Exception ex)
        {
            _owner = null;
            Log.Error("打开希沃悬浮窗失败", ex);
            try
            {
                await owner.Dispatcher.InvokeAsync(() =>
                {
                    if (owner.IsVisible)
                    {
                        MessageBox.Show(owner, "无法打开希沃悬浮窗。", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    else
                    {
                        MessageBox.Show("无法打开希沃悬浮窗。", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                });
            }
            catch (Exception uiEx)
            {
                Log.Error("显示打开悬浮窗失败提示时出错", uiEx);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _opening, 0);
        }
    }

    private static void OpenOnUiThread(Window owner, IDesktopModeProvider provider)
    {
        if (provider.IsInDesktopMode)
        {
            if (IsStandalone) ReturnToOwner(provider);
            return;
        }

        _ownerState = owner.WindowState;
        _owner = owner;
        EN.CommandOptions.DesktopSubMode = "SelectMode";
        // Cloud 进程拥有此会话，没有需要恢复的授课进程。
        provider.Start(new GoToDesktopModeParam
        {
            SourceProcessID = Environment.ProcessId,
            SubMode = "SelectMode",
            DisplayWindowPosition = owner.PointToScreen(new Point(owner.ActualWidth / 2, owner.ActualHeight / 2))
        });

        var toolbar = Application.Current.Windows.OfType<DesktopBoardToolbarWindow>()
            .FirstOrDefault(window => window.IsVisible);
        if (toolbar == null)
        {
            provider.Stop();
            throw new InvalidOperationException("希沃未显示桌面工具栏。");
        }
        toolbar.IsVisibleChanged += OnToolbarVisibilityChanged;
        DesktopToolbar.ApplyOrder();
        DesktopToolbar.SelectClickThrough(toolbar);
        owner.WindowState = WindowState.Minimized;
    }

    private static void OnToolbarVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is DesktopBoardToolbarWindow { IsVisible: false } toolbar)
        {
            toolbar.IsVisibleChanged -= OnToolbarVisibilityChanged;
            _owner = null;
            DesktopToolbar.ApplyOrder();
        }
    }

    private static void ReturnToOwner(IDesktopModeProvider provider)
    {
        if (_owner is not { } owner)
        {
            return;
        }

        try
        {
            provider.Stop();
            if (owner.IsVisible)
            {
                owner.WindowState = _ownerState;
                owner.Activate();
            }
        }
        catch (Exception ex)
        {
            Log.Error("退出希沃悬浮窗失败", ex);
        }
    }
}
