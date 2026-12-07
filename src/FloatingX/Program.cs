using System;
using System.Threading.Tasks;
using System.Windows;
using Cvte.EasiNote;
using Cvte.IO;

namespace FloatingX;

internal sealed class Program : dotnetCampus.EasiPlugins.EasiPlugin
{
    protected override async Task OnRunningAsync()
    {
        try
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                return;
            }

            // 授课 Shell 通过 GoToDesktopMode 把桌面批注交给 Cloud 进程。
            if (EN.CommandOptions.IsCloud)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    DesktopToolbar.Register(BlankWhiteboard.Register());
                });
            }
            else
            {
                await dispatcher.InvokeAsync(DisplaySettingsEntry.Register);
            }
        }
        catch (Exception ex)
        {
            Log.Error("悬浮窗增强插件初始化失败", ex);
        }
    }
}
