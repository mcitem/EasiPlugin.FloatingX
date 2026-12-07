using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Cvte.EasiNote.UI;
using Cvte.EasiNote.UI.EasiNote5C.Toolbar;
using Cvte.IO;

namespace FloatingX;

internal static class DisplaySettingsEntry
{
    private const string ClassicMinimizeAutomationId = "Minimize";
    private const string ClassicMinimizeName = "MinimizeButton";
    private const string FiveCMinimizeItemKey = "Minimization";
    private static readonly ConditionalWeakTable<DependencyObject, object> AttachedToolbars = new();
    private static bool _registered;

    internal static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        EventManager.RegisterClassHandler(typeof(DisplayToolBar), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => AttachClassicMinimizeButton((DisplayToolBar)sender)));
        EventManager.RegisterClassHandler(typeof(EasiNote5CDisplayToolbar), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => AttachFiveCMinimizeButton((EasiNote5CDisplayToolbar)sender)));
        EventManager.RegisterClassHandler(typeof(DisplayToolBar), FrameworkElement.SizeChangedEvent,
            new SizeChangedEventHandler((sender, _) => AttachClassicMinimizeButton((DisplayToolBar)sender)));
        EventManager.RegisterClassHandler(typeof(EasiNote5CDisplayToolbar), FrameworkElement.SizeChangedEvent,
            new SizeChangedEventHandler((sender, _) => AttachFiveCMinimizeButton((EasiNote5CDisplayToolbar)sender)));

        foreach (Window window in Application.Current.Windows)
        {
            foreach (DisplayToolBar toolbar in SettingsGestureHelper.Descendants(window).OfType<DisplayToolBar>())
            {
                AttachClassicMinimizeButton(toolbar);
            }
            foreach (EasiNote5CDisplayToolbar toolbar in SettingsGestureHelper.Descendants(window).OfType<EasiNote5CDisplayToolbar>())
            {
                AttachFiveCMinimizeButton(toolbar);
            }
        }
    }

    private static void AttachClassicMinimizeButton(DisplayToolBar toolbar)
    {
        if (toolbar.Dispatcher.CheckAccess())
        {
            AttachClassicMinimizeButtonCore(toolbar);
        }
        else
        {
            toolbar.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
                new Action(() => AttachClassicMinimizeButtonCore(toolbar)));
        }
    }

    private static void AttachClassicMinimizeButtonCore(DisplayToolBar toolbar)
    {
        if (AttachedToolbars.TryGetValue(toolbar, out _))
        {
            return;
        }

        try
        {
            var button = FindClassicMinimizeButton(toolbar);
            if (button == null)
            {
                return;
            }

            SettingsGestureHelper.Attach(button, () => Window.GetWindow(toolbar), OpenSettings,
                installCommandGuard: true);
            AttachedToolbars.AddOrUpdate(toolbar, new object());
        }
        catch (Exception ex)
        {
            Log.Error("挂接经典授课最小化按钮设置手势失败", ex);
        }
    }

    private static ButtonBase? FindClassicMinimizeButton(DependencyObject root)
    {
        foreach (ButtonBase button in SettingsGestureHelper.Descendants(root).OfType<ButtonBase>())
        {
            if (string.Equals(AutomationProperties.GetAutomationId(button), ClassicMinimizeAutomationId,
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(button.Name, ClassicMinimizeName, StringComparison.Ordinal))
            {
                return button;
            }
        }

        return null;
    }

    private static void AttachFiveCMinimizeButton(EasiNote5CDisplayToolbar toolbar)
    {
        if (toolbar.Dispatcher.CheckAccess())
        {
            AttachFiveCMinimizeButtonCore(toolbar);
        }
        else
        {
            toolbar.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
                new Action(() => AttachFiveCMinimizeButtonCore(toolbar)));
        }
    }

    private static void AttachFiveCMinimizeButtonCore(EasiNote5CDisplayToolbar toolbar)
    {
        AttachFiveCMinimizeButtonCore(toolbar, remainingRetries: 3);
    }

    private static void AttachFiveCMinimizeButtonCore(EasiNote5CDisplayToolbar toolbar, int remainingRetries)
    {
        if (AttachedToolbars.TryGetValue(toolbar, out _))
        {
            return;
        }

        try
        {
            var item = toolbar.LeftAreaTools?.FirstOrDefault(x => x.Key == FiveCMinimizeItemKey);
            if (item == null)
            {
                return;
            }

            foreach (var button in SettingsGestureHelper.Descendants(toolbar).OfType<ButtonBase>())
            {
                if (!ReferenceEquals(button.DataContext, item) &&
                    !string.Equals(AutomationProperties.GetAutomationId(button), FiveCMinimizeItemKey,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                SettingsGestureHelper.Attach(button, () => Window.GetWindow(toolbar), OpenSettings,
                    installCommandGuard: true);
                AttachedToolbars.AddOrUpdate(toolbar, new object());
                return;
            }

            if (!toolbar.IsLoaded || remainingRetries <= 0)
            {
                return;
            }

            toolbar.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => AttachFiveCMinimizeButtonCore(toolbar, remainingRetries - 1)));
        }
        catch (Exception ex)
        {
            Log.Error("挂接 5C 授课最小化按钮设置手势失败", ex);
        }
    }

    private static void OpenSettings(Window? owner)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            OpenSettingsCore(owner);
        }
        else
        {
            dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => OpenSettingsCore(owner)));
        }
    }

    private static void OpenSettingsCore(Window? owner)
    {
        try
        {
            SettingsBackdrop.ShowModal(owner);
        }
        catch (Exception ex)
        {
            Log.Error("打开悬浮窗设置失败", ex);
        }
    }
}
