# FloatingX 开发说明

## 环境与构建

使用 Windows 10 或更高版本、支持 .NET 6 Windows/WPF 项目的 .NET SDK，以及已经安装并至少启动过一次的希沃白板 5。插件 SDK 会读取本机希沃安装信息并引用宿主程序集。

```powershell
dotnet restore EasiPlugin.FloatingX.sln
dotnet build EasiPlugin.FloatingX.sln -c Release
```

NuGet 依赖通过 `NuGet.config` 从 NuGet.org 还原。Release 安装包和插件包输出到仓库根目录的 `bin/Release/`，用于上传 GitHub Releases。SDK 的 Debug 构建可能在本机希沃扩展目录中建立调试链接，测试前应检查已有安装。

## 项目结构

- `src/FloatingX/Program.cs` 在 Cloud 进程注册桌面浮球增强，在 Shell 进程挂接授课最小化按钮的悬浮窗设置手势。
- `src/FloatingX/Entry/` 存放桌面批注和宿主界面入口。
  - `BlankWhiteboard.cs` 添加设置中心标题栏入口，已登录时按配置决定是否优先打开 `ICoursewareCache` 返回的最近更新课件；未登录、关闭“优先打开最近课件”或未能打开最近课件时，在后台自动创建临时空白课件并打开。通过 Shell 窗口事件等待激活时机。
  - `DesktopLauncher.cs` 从登录窗口或 Cloud 主界面启动原生桌面批注，并处理返回入口窗口。
  - `DisplaySettingsEntry.cs` 监听经典授课与 5C 授课工具栏，为最小化按钮挂接右键/长按设置手势。
- `src/FloatingX/Toolbar/` 存放原生桌面浮球扩展。
  - `DesktopToolbar.cs` 扩展原生工具集合、按钮样式和展开布局。
  - `DesktopToolbarBehavior.cs` 解除原生闲置超时及拖动收起回调，保留主按钮点击切换。
  - `ToolbarIcons.cs` 提供设置页与原生桌面工具栏共用的几何图标和浮球标志。
- `src/FloatingX/Settings/` 存放设置窗口、设置持久化与设置蒙版。
  - `FloatingSettingsWindow.xaml` 与代码文件提供按钮鼠标/触摸拖放排序、独立显示开关、优先打开最近课件开关及排列预览，调整后即时保存生效。
  - `FloatingSettings.cs` 将设置原子写入 `%LOCALAPPDATA%/EasiPlugin.FloatingX/settings.json`，读取失败时使用默认值。
  - `SettingsBackdrop.cs` 基于宿主 `SafeWindow` 显示设置窗口的模态蒙版，并处理关闭后的宿主焦点恢复。
- `src/FloatingX/Presentation/` 存放放映跟踪、翻页与笔迹切换。
  - `PresentationInput.cs` 通过 Windows 前台事件跟踪外部全屏窗口和确认焦点。整页按钮在后台调用 COM，无法使用时重新确认目标再发送左右方向键。
  - `SlideNavigation.cs` 按放映进程连接正在运行的 WPS 或 PowerPoint，通过活动放映和窗口标题核对目标，再跳转到下一张或上一张未隐藏的幻灯片。
  - `PresentationInk.cs` 在桌面批注层可见时读取当前放映页，按放映窗口、文稿和 `SlideID` 在内存中切换原生笔画。
- `src/FloatingX/Utils/` 存放通用宿主事件与手势辅助。
  - `SettingsGestureHelper.cs` 在不改变按钮普通点击的前提下附加右键和长按设置入口。
  - `WindowEvents.cs` 声明 Windows 前台、显示和销毁窗口事件钩子。
- `build/Version.props` 管理版本号。
- `Directory.Build.props` 管理作者、仓库地址和构建元数据。

插件 ID 与程序集名称均为 `EasiPlugin.FloatingX`，显示名称为「希沃悬浮窗增强」，作者为 `mcitem`。

## 实机验证

构建通过后，在目标希沃版本检查以下操作。

1. 进入经典授课界面，在左下角“最小化”按钮上右键或长按约 550 毫秒，确认只打开一个悬浮窗设置中心；普通短按仍只执行最小化，不会同时弹出设置。5C 授课工具栏同样支持右键/长按打开设置。在顶部排列预览与下方按钮列表中分别用鼠标拖动或大屏触摸长按（约 260 毫秒）调整九个按钮的顺序，并切换显示开关，确认改动即时生效且重启后保留。检查首尾插入、列表手指滑动不误触排序、Esc 取消鼠标拖放与列表边缘自动滚动。点击“恢复默认”可重置顺序和显示状态，点击“完成”关闭设置窗口。四个原生按钮均可隐藏并重新开启，全部隐藏时保留设置入口。

   授课端不再向“更多”弹层注册入口，而是通过 `EventManager.RegisterClassHandler` 监听 `DisplayToolBar` 与 `EasiNote5CDisplayToolbar` 的加载，对最小化按钮挂接右键与长按手势；长按后松手不会触发原最小化命令。
2. 最小化后展开原生浮球，原有工具与清屏、左右按钮均可使用。
3. 分别用 WPS 和 PowerPoint 全屏放映含动画和隐藏页的文件。选择笔写一笔，验证上一步／下一步推进动画或页面，整页按钮跳过剩余动画和隐藏页，在首尾页停留。用不支持 COM 的全屏放映验证整页按钮回退到方向键，并确认笔模式保持选中。
4. 清屏后继续写，确认笔迹清除并且可以直接再次落笔。
5. 使用原生恢复按钮打开最近课件，检查展开、收起及显示缩放。
6. 分别从未登录的登录窗口和主界面点击双箭头按钮打开悬浮窗，确认可以书写、擦除和清屏；在双箭头按钮上右键或长按约 550 毫秒应打开设置，普通点击仍只打开悬浮窗。未登录状态下点放大按钮应始终直接打开空白白板（提示为“打开空白白板”），不尝试读取最近课件；已登录时，开启“优先打开最近课件”点放大按钮应打开最近课件（未能打开时自动创建空白课件），关闭该开关时直接打开空白白板，且按钮提示随开关变化。从授课模式进入时检查它返回原课件。
7. 在未登录和已登录状态分别打开普通课件，检查顶部激活横幅与云同步保持宿主默认行为；确认只有未能打开最近课件时才创建临时空白课件。
8. 工具展开后闲置超过 60 秒，检查保持展开。分别在展开和收起时拖动主按钮，检查原状态保留；点击主按钮应正常切换。修改按钮排序或显示开关后，检查展开状态和按钮布局。

9. 在 WPS 和 PowerPoint 分别给两页写不同的笔迹，用浮球和键盘来回翻页，确认每页恢复自己的笔迹。推进页内动画时确认笔迹保留。用原生橡皮擦修改恢复的笔迹，再用清屏清除其中一页，确认另一页仍保留。退出并重开全屏放映，确认新会话从空白开始。

页绑定使用最近的外部前台全屏放映窗口。浮球显示、放映窗口变化或收到 COM 放映事件时，插件在后台查询页 ID。如果事件早于实际换页，会在约 750 毫秒内做有限次确认。切到普通桌面时恢复桌面笔迹。墨迹仅保留在放映和桌面批注会话的内存中。对多显示器和不同希沃版本，应分别做实机验证。

## 来源与发布

项目基于 [EasiNote/EasiPlugin.Sample](https://github.com/EasiNote/EasiPlugin.Sample) 开发，使用 `dotnetCampus.EasiPlugin.Sdk`。仓库中的 [原生插件开发技能](easinote-native-plugin-development/SKILL.md) 保留了宿主开发的参考资料。

提交源码、项目配置、开发文档和 LICENSE。`bin/`、`obj/`、IDE 用户设置、日志、附件和 NuGet 包缓存已排除在 Git 上传内容之外。
