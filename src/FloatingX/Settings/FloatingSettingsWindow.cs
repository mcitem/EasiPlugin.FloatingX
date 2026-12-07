using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cvte.Windows.Controls;

namespace FloatingX;

internal sealed partial class FloatingSettingsWindow : SafeWindow
{
    private readonly ToolbarIcons _icons;
    private Point _dragStart;
    private ButtonOption? _dragCandidate;
    private ButtonOption? _dragged;
    private int _dropInsertion = -1;
    private bool _touchReorder;
    private long _lastDragScroll;
    private readonly DispatcherTimer _reorderHoldTimer;
    private TouchDevice? _reorderTouch;
    private ItemsControl? _reorderItems;
    private bool _touchDragging;
    private bool _suppressApply;
    public ObservableCollection<ButtonOption> Buttons { get; } = new();
    public ImageSource? AnchorIcon => _icons.Anchor;

    internal FloatingSettingsWindow(Window? owner)
    {
        _reorderHoldTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(260)
        };
        _reorderHoldTimer.Tick += OnReorderHoldElapsed;
        InitializeComponent();
        if (owner != null)
        {
            Owner = owner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _icons = new ToolbarIcons(this);
        // 复用宿主语义颜色；独立预览时使用窗口自有的后备色。
        foreach (var pair in new[] {
            ("Accent", "Brush.Accent.Normal"), ("AccentHover", "Brush.Accent.Light"),
            ("Ink", "Brush.Text.Dark"), ("Muted", "Brush.Text.Normal"),
            ("Line", "Brush.BorderBrush.Lighter") })
        {
            if ((owner != null ? owner.TryFindResource(pair.Item2) : Application.Current?.TryFindResource(pair.Item2)) is Brush brush)
            {
                Resources[pair.Item1] = brush;
            }
        }
        if (TryFindResource("Style.ShadowDialog") is Style style) Style = style;
        Height = Math.Min(830, SystemParameters.WorkArea.Height - 48);
        PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (args.StylusDevice?.TabletDevice?.Type != TabletDeviceType.Touch)
            {
                ClearDragCandidate();
            }
        };
        PreviewMouseLeftButtonUp += (_, _) => ClearDragCandidate();
        Closed += (_, _) => CancelTouchReorder();
        DataContext = this;
        FloatingSettings.ReloadIfChanged();
        Populate(useSavedOrder: true);
    }

    private void Populate(bool useSavedOrder)
    {
        _suppressApply = true;
        try
        {
            Buttons.Clear();
            PreferRecentCoursewareSwitch.IsChecked = !useSavedOrder || FloatingSettings.Current.PreferRecentCourseware;
            var hidden = useSavedOrder ? FloatingSettings.Current.HiddenButtons : FloatingSettings.DefaultHiddenButtons;
            foreach (var choice in DesktopToolbar.GetButtons(useSavedOrder))
            {
                var option = new ButtonOption(choice, _icons.Get(choice), !hidden.Contains(choice.Key));
                option.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(ButtonOption.IsShown)) return;
                    UpdateEmptyHint();
                    ApplyChanges();
                };
                Buttons.Add(option);
            }
        }
        finally
        {
            _suppressApply = false;
        }
        UpdateEmptyHint();
    }

    private void ApplyChanges()
    {
        if (_suppressApply) return;
        try
        {
            FloatingSettings.Save(Buttons.Select(option => option.Key),
                Buttons.Where(option => !option.IsShown).Select(option => option.Key),
                PreferRecentCoursewareSwitch.IsChecked != false);
            DesktopToolbar.ApplyOrder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "设置保存失败，请检查本机用户目录是否可写。\n" + ex.Message,
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BeginReorder(object sender, MouseButtonEventArgs args)
    {
        if (args.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch)
        {
            return;
        }

        SetDragCandidate((sender as FrameworkElement)?.DataContext as ButtonOption);
        _dragStart = args.GetPosition(this);
    }

    private void BeginReorderTouch(object sender, TouchEventArgs args)
    {
        if (_reorderTouch != null)
        {
            return;
        }

        if (sender is not FrameworkElement source || source.DataContext is not ButtonOption option)
        {
            return;
        }

        ClearDragCandidate();
        ClearDropMark();
        _touchReorder = true;
        _touchDragging = false;
        _reorderTouch = args.TouchDevice;
        _reorderItems = FindAncestor<ItemsControl>(source);
        _dragStart = args.GetTouchPoint(this).Position;
        _dragCandidate = option;
        bool isPreview = ReferenceEquals(_reorderItems, PreviewItems);
        if (isPreview)
        {
            option.IsDragActive = true;
            if (!args.TouchDevice.Capture(this))
            {
                CancelTouchReorder();
                return;
            }

            args.Handled = true;
        }

        _reorderHoldTimer.Stop();
        _reorderHoldTimer.Start();
    }

    private void ContinueReorder(object sender, MouseEventArgs args)
    {
        if (_touchReorder) return;
        if (args.LeftButton != MouseButtonState.Pressed) { ClearDragCandidate(); return; }
        TryStartDrag(args.GetPosition(this), args);
    }

    private void ContinueReorderTouch(object sender, TouchEventArgs args)
    {
        if (!ReferenceEquals(args.TouchDevice, _reorderTouch))
        {
            return;
        }

        var point = args.GetTouchPoint(this).Position;
        if (!_touchDragging)
        {
            if (Math.Abs(point.X - _dragStart.X) > 12 || Math.Abs(point.Y - _dragStart.Y) > 12)
            {
                CancelTouchReorder();
            }

            return;
        }

        args.Handled = true;
        UpdateTouchDropTarget(point);
    }

    private void TryStartDrag(Point point, InputEventArgs args)
    {
        if (_dragCandidate == null || _dragged != null) return;
        if (Math.Abs(point.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(point.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragged = _dragCandidate;
        _dragCandidate = null;
        _dragged.IsDragActive = true;
        try
        {
            DragDrop.DoDragDrop(this, new DataObject(typeof(ButtonOption), _dragged), DragDropEffects.Move);
        }
        finally
        {
            ClearDropMark();
            _dragged.IsDragActive = false;
            _dragged = null;
        }
        args.Handled = true;
    }

    private void FinishReorderTouch(object sender, TouchEventArgs args)
    {
        if (!ReferenceEquals(args.TouchDevice, _reorderTouch))
        {
            return;
        }

        _reorderHoldTimer.Stop();
        bool wasDragging = _touchDragging;
        bool wasPreview = ReferenceEquals(_reorderItems, PreviewItems);
        if (_touchDragging && _dragged != null && _dropInsertion >= 0)
        {
            MoveDraggedTo(_dropInsertion);
        }

        CancelTouchReorder();
        if (wasDragging || wasPreview)
        {
            args.Handled = true;
        }
    }

    private void OnReorderHoldElapsed(object? sender, EventArgs e)
    {
        _reorderHoldTimer.Stop();
        if (_reorderTouch == null || _dragCandidate == null)
        {
            return;
        }

        if (!ReferenceEquals(_reorderTouch.Captured, this) && !_reorderTouch.Capture(this))
        {
            CancelTouchReorder();
            return;
        }

        _dragged = _dragCandidate;
        _dragCandidate = null;
        _dragged.IsDragActive = true;
        _touchDragging = true;
    }

    private void CancelReorderTouchCapture(object sender, TouchEventArgs args)
    {
        if (!ReferenceEquals(args.TouchDevice, _reorderTouch))
        {
            return;
        }

        _reorderTouch = null;
        CancelTouchReorder();
    }

    private void CancelTouchReorder()
    {
        _reorderHoldTimer.Stop();
        if (_dragCandidate != null)
        {
            _dragCandidate.IsDragActive = false;
            _dragCandidate = null;
        }
        if (_dragged != null)
        {
            _dragged.IsDragActive = false;
            _dragged = null;
        }

        ClearDropMark();
        _touchReorder = false;
        _touchDragging = false;
        _reorderItems = null;
        var touch = _reorderTouch;
        _reorderTouch = null;
        if (touch != null && ReferenceEquals(touch.Captured, this))
        {
            touch.Capture(null);
        }
    }

    private void UpdateTouchDropTarget(Point point)
    {
        if (_reorderItems == null)
        {
            return;
        }

        bool horizontal = ReferenceEquals(_reorderItems, PreviewItems);
        if (!horizontal)
        {
            try
            {
                double scrollY = ToolScroll.TransformToAncestor(this).Inverse.Transform(point).Y;
                ScrollListByEdgeY(scrollY);
            }
            catch (InvalidOperationException)
            {
                // 视图尚未布局完成时跳过边缘滚动。
            }
        }

        var host = horizontal ? (FrameworkElement)PreviewHost : ListHost;
        Point local;
        try
        {
            local = host.TransformToAncestor(this).Inverse.Transform(point);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (!TryResolveGap(_reorderItems, host, local, horizontal, out int insertion, out double gapCenter, out bool isOrigin))
        {
            ClearDropMark();
            return;
        }

        _dropInsertion = insertion;
        if (isOrigin) HideIndicator();
        else ShowIndicator(horizontal, gapCenter);
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null)
        {
            if (node is T result)
            {
                return result;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }

    private void SetDragCandidate(ButtonOption? option)
    {
        ClearDragCandidate();
        _dragCandidate = option;
        if (option != null)
        {
            option.IsDragActive = true;
        }
    }

    private void ClearDragCandidate()
    {
        if (_dragCandidate != null)
        {
            _dragCandidate.IsDragActive = false;
            _dragCandidate = null;
        }
    }

    private bool IsLocalDrag(DragEventArgs args) => _dragged != null &&
        ReferenceEquals(args.Data.GetData(typeof(ButtonOption)), _dragged);

    private void DragOverRow(object sender, DragEventArgs args)
    {
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if (!IsLocalDrag(args)) return;
        if (UpdateDropTarget(ListItems, ListHost, args.GetPosition(ListHost), horizontal: false))
        {
            args.Effects = DragDropEffects.Move;
        }
    }

    private void DragLeaveRow(object sender, DragEventArgs args) => ClearDropMark();

    private void DropOnRow(object sender, DragEventArgs args)
    {
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if (IsLocalDrag(args) && UpdateDropTarget(ListItems, ListHost, args.GetPosition(ListHost), horizontal: false))
        {
            MoveDraggedTo(_dropInsertion);
            args.Effects = DragDropEffects.Move;
        }
        ClearDropMark();
    }

    private void DragOverPreview(object sender, DragEventArgs args)
    {
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if (!IsLocalDrag(args)) return;
        if (UpdateDropTarget(PreviewItems, PreviewHost, args.GetPosition(PreviewHost), horizontal: true))
        {
            args.Effects = DragDropEffects.Move;
        }
    }

    private void DragLeavePreview(object sender, DragEventArgs args) => ClearDropMark();

    private void DropOnPreview(object sender, DragEventArgs args)
    {
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if (IsLocalDrag(args) && UpdateDropTarget(PreviewItems, PreviewHost, args.GetPosition(PreviewHost), horizontal: true))
        {
            MoveDraggedTo(_dropInsertion);
            args.Effects = DragDropEffects.Move;
        }
        ClearDropMark();
    }

    private bool UpdateDropTarget(ItemsControl items, FrameworkElement host, Point position, bool horizontal)
    {
        if (!TryResolveGap(items, host, position, horizontal, out int insertion, out double gapCenter, out bool isOrigin))
        {
            ClearDropMark();
            return false;
        }

        _dropInsertion = insertion;
        // 位置始终算有效落点，原地只隐藏指示线，避免出现禁止符号。
        if (isOrigin) HideIndicator();
        else ShowIndicator(horizontal, gapCenter);
        return true;
    }

    /// <summary>
    /// 把指针位置解析成元素之间的唯一空隙：返回插入索引与空隙中心坐标。
    /// 以元素中心为分界，同一个空隙只会命中一个索引。
    /// </summary>
    private bool TryResolveGap(ItemsControl items, FrameworkElement host, Point position, bool horizontal,
        out int insertion, out double gapCenter, out bool isOrigin)
    {
        insertion = -1;
        gapCenter = 0;
        isOrigin = false;
        var bounds = new List<(int Index, Rect Rect)>();
        for (int index = 0; index < items.Items.Count; index++)
        {
            if (items.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
            {
                continue;
            }

            // 折叠的隐藏项尺寸为 0，不能参与空隙计算。
            if (!container.IsVisible || container.RenderSize.Width <= 0 || container.RenderSize.Height <= 0)
            {
                continue;
            }

            try
            {
                bounds.Add((index, container.TransformToAncestor(host)
                    .TransformBounds(new Rect(container.RenderSize))));
            }
            catch (InvalidOperationException)
            {
                // 容器尚未完成布局时不给落点。
                return false;
            }
        }

        if (bounds.Count == 0) return false;

        double coordinate = horizontal ? position.X : position.Y;
        int slot = bounds.Count(entry =>
            (horizontal ? entry.Rect.Left + entry.Rect.Width / 2 : entry.Rect.Top + entry.Rect.Height / 2) < coordinate);
        slot = Math.Clamp(slot, 0, bounds.Count);

        double previous = slot == 0
            ? (horizontal ? bounds[0].Rect.Left : bounds[0].Rect.Top)
            : (horizontal ? bounds[slot - 1].Rect.Right : bounds[slot - 1].Rect.Bottom);
        double next = slot == bounds.Count
            ? (horizontal ? bounds[^1].Rect.Right : bounds[^1].Rect.Bottom)
            : (horizontal ? bounds[slot].Rect.Left : bounds[slot].Rect.Top);
        gapCenter = (previous + next) / 2;
        insertion = slot == 0 ? 0 : bounds[slot - 1].Index + 1;

        // 落回原位前后两侧的空隙属于同一位置，只是不画指示线。
        int draggedIndex = _dragged == null ? -1 : Buttons.IndexOf(_dragged);
        isOrigin = insertion == draggedIndex || insertion == draggedIndex + 1;
        return true;
    }

    private void MoveDraggedTo(int insertion)
    {
        if (_dragged == null) return;
        int from = Buttons.IndexOf(_dragged);
        if (from < 0 || insertion < 0) return;
        int target = insertion > from ? insertion - 1 : insertion;
        if (target == from) return;
        Buttons.Move(from, target);
        ApplyChanges();
    }

    private void ScrollWhileDragging(object sender, DragEventArgs args)
    {
        if (!IsLocalDrag(args)) return;
        ScrollListByEdgeY(args.GetPosition(ToolScroll).Y);
    }

    private void ScrollListByEdgeY(double y)
    {
        // 限制滚动频率，保持拖到列表边缘时的移动速度稳定。
        long now = Environment.TickCount64;
        if (now - _lastDragScroll < 70) return;
        if (y < 32) ToolScroll.ScrollToVerticalOffset(ToolScroll.VerticalOffset - 18);
        else if (y > ToolScroll.ActualHeight - 32) ToolScroll.ScrollToVerticalOffset(ToolScroll.VerticalOffset + 18);
        else return;
        _lastDragScroll = now;
    }

    private void ShowIndicator(bool horizontal, double gapCenter)
    {
        var indicator = horizontal ? PreviewIndicator : ListIndicator;
        double extent = horizontal ? indicator.ActualWidth : indicator.ActualHeight;
        double offset = gapCenter - extent / 2;
        // 只移动指示器自身，不改任何布局属性。
        if (indicator.RenderTransform is TranslateTransform translate)
        {
            if (horizontal) translate.X = offset;
            else translate.Y = offset;
        }
        AnimateMarkOpacity(indicator, 1);
    }

    private static void AnimateMarkOpacity(UIElement mark, double to)
    {
        var animation = new System.Windows.Media.Animation.DoubleAnimation
        {
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(110)),
            EasingFunction = new System.Windows.Media.Animation.CubicEase
            {
                EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
            }
        };
        mark.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private void HideIndicator()
    {
        AnimateMarkOpacity(PreviewIndicator, 0);
        AnimateMarkOpacity(ListIndicator, 0);
    }

    private void ClearDropMark()
    {
        HideIndicator();
        _dropInsertion = -1;
    }

    private void UpdateEmptyHint()
    {
        EmptyHint.Visibility = Buttons.Any(option => option.IsShown) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreferRecentCoursewareChanged(object sender, RoutedEventArgs args)
    {
        ApplyChanges();
    }

    private void Reset(object sender, RoutedEventArgs args)
    {
        Populate(useSavedOrder: false);
        ApplyChanges();
    }

    private void Save(object sender, RoutedEventArgs args)
    {
        Close();
    }

    public sealed class ButtonOption : INotifyPropertyChanged
    {
        private bool _isShown;
        public string Key { get; }
        public string Label { get; }
        public string Description { get; }
        public ImageSource Icon { get; }
        private bool _isDragActive;
        public bool IsDragActive
        {
            get => _isDragActive;
            internal set
            {
                if (_isDragActive == value) return;
                _isDragActive = value;
                Changed(nameof(IsDragActive));
            }
        }
        public bool IsShown
        {
            get => _isShown;
            set { if (_isShown == value) return; _isShown = value; Changed(nameof(IsShown)); }
        }
        internal ButtonOption(DesktopToolbar.ButtonChoice choice, ImageSource icon, bool shown)
        {
            Key = choice.Key; Label = choice.Label; Description = choice.Description;
            Icon = icon; _isShown = shown;
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
