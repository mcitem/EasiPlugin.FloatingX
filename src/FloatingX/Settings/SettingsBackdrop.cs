using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Cvte.IO;
using Cvte.Windows.Controls;
using Forms = System.Windows.Forms;

namespace FloatingX;

internal static class SettingsBackdrop
{
    private static FloatingSettingsWindow? _activeWindow;

    internal static bool ActivateIfOpen()
    {
        if (_activeWindow is not { } window)
        {
            return false;
        }

        try
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("激活悬浮窗设置失败", ex);
            if (ReferenceEquals(_activeWindow, window))
            {
                _activeWindow = null;
            }

            return false;
        }
    }

    internal static void ShowModal(Window? owner)
    {
        if (ActivateIfOpen())
        {
            return;
        }

        var bounds = GetBackdropBounds(owner);
        var backdropBackground = new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
        backdropBackground.Freeze();
        var backdrop = new SafeWindow
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = backdropBackground,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height
        };
        if (owner != null && owner.IsVisible)
        {
            backdrop.Owner = owner;
            if (owner.Topmost)
            {
                backdrop.Topmost = true;
            }
        }

        var hintBackground = new SolidColorBrush(Color.FromArgb(0xE6, 0x24, 0x33, 0x2E));
        hintBackground.Freeze();
        var hint = new Border
        {
            Background = hintBackground,
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 28, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = "请先完成或关闭当前悬浮窗设置",
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium
            }
        };

        var hintTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.8)
        };
        hintTimer.Tick += (_, _) =>
        {
            hint.Visibility = Visibility.Collapsed;
            hintTimer.Stop();
        };

        var backdropContent = new Grid
        {
            Background = Brushes.Transparent
        };
        backdropContent.Children.Add(hint);
        backdrop.Content = backdropContent;

        void ShowHint()
        {
            ActivateIfOpen();
            hint.Visibility = Visibility.Visible;
            hintTimer.Stop();
            hintTimer.Start();
        }

        backdrop.PreviewMouseDown += (_, args) =>
        {
            ShowHint();
            args.Handled = true;
        };
        backdrop.PreviewTouchDown += (_, args) =>
        {
            ShowHint();
            args.Handled = true;
        };

        var window = new FloatingSettingsWindow(owner);
        try
        {
            _activeWindow = window;
            backdrop.Show();
            window.Owner = backdrop;
            window.ShowDialog();
        }
        finally
        {
            hintTimer.Stop();
            try
            {
                backdrop.IsHitTestVisible = false;
                backdrop.Topmost = false;
                if (owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized)
                {
                    owner.Activate();
                }

                backdrop.Close();
            }
            catch (InvalidOperationException ex)
            {
                Log.Error("关闭悬浮窗设置蒙版失败", ex);
            }

            if (ReferenceEquals(_activeWindow, window))
            {
                _activeWindow = null;
            }
        }

        if (owner != null && owner.IsVisible)
        {
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    if (owner.IsVisible && owner.WindowState != WindowState.Minimized)
                    {
                        owner.Activate();
                    }
                }
                catch (InvalidOperationException ex)
                {
                    Log.Error("恢复宿主窗口焦点失败", ex);
                }
            }));
        }

    }

    private static Rect GetBackdropBounds(Window? owner)
    {
        if (owner == null || !owner.IsVisible)
        {
            return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        }

        if (owner.WindowState != WindowState.Maximized)
        {
            return new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        }

        try
        {
            var handle = new WindowInteropHelper(owner).Handle;
            var screen = Forms.Screen.FromHandle(handle);
            var dpi = VisualTreeHelper.GetDpi(owner);
            var bounds = screen.Bounds;
            return new Rect(
                bounds.Left / dpi.DpiScaleX,
                bounds.Top / dpi.DpiScaleY,
                bounds.Width / dpi.DpiScaleX,
                bounds.Height / dpi.DpiScaleY);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Log.Error("计算悬浮窗设置蒙版范围失败", ex);
            return new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        }
    }
}
