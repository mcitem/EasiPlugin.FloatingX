using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Cvte.EasiNote.UI.DesktopMode;
using Cvte.IO;

namespace FloatingX;

internal static class DesktopToolbarBehavior
{
    internal static void KeepManualCollapse(DesktopToolBarControl control, DependencyObject? anchor)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            if (typeof(DesktopToolBarControl).GetField("_autoHideTimer", flags)?.GetValue(control) is DispatcherTimer timer)
            {
                var timeout = typeof(DesktopToolBarControl).GetMethods(flags)
                    .FirstOrDefault(method => method.Name.StartsWith("<SetAutoHideTimer>", StringComparison.Ordinal));
                if (timeout != null)
                {
                    timer.Tick -= (EventHandler)timeout.CreateDelegate(typeof(EventHandler), control);
                }

                timer.Stop();
                // 原生展开动画会重新启动此计时器。让计时器在下一次计时到达时停止，
                // 同时不改变用户的展开或收起状态。
                timer.Tick += (_, _) => timer.Stop();
            }
        }
        catch (Exception ex)
        {
            Log.Error("解除桌面浮球自动收起计时器失败", ex);
        }

        if (anchor == null)
        {
            return;
        }

        try
        {
            var dragging = WindowDraggingExtension.GetDragWindow(anchor);
            var collapseOnDrag = typeof(DesktopToolBarControl).GetMethod("WindowDraggingExtension_OnDragging", flags);
            if (dragging != null && collapseOnDrag != null)
            {
                dragging.Dragging -= (EventHandler)collapseOnDrag.CreateDelegate(typeof(EventHandler), control);
            }
        }
        catch (Exception ex)
        {
            Log.Error("解除桌面浮球拖动收起回调失败", ex);
        }
    }
}
