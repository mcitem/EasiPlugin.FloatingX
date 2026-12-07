using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cvte.IO;

namespace FloatingX;

/// <summary>
/// 为现有按钮添加右键或长按快捷操作，同时不改变其普通点击行为。
/// </summary>
internal static class SettingsGestureHelper
{
    private const double LongPressMilliseconds = 550;
    private const double MoveTolerance = 16;
    private static readonly ConditionalWeakTable<UIElement, GestureState> States = new();
    private static readonly PropertyInfo? IsPressedProperty =
        typeof(ButtonBase).GetProperty("IsPressed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    internal static void Attach(UIElement target, Func<Window?> getOwner, Action<Window?> openSettings,
        bool installCommandGuard = false)
    {
        if (States.TryGetValue(target, out _))
        {
            return;
        }

        var state = new GestureState(target, getOwner, openSettings, installCommandGuard);
        States.Add(target, state);
        state.Attach();
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class GestureState
    {
        private readonly UIElement _target;
        private readonly Func<Window?> _getOwner;
        private readonly Action<Window?> _openSettings;
        private readonly bool _installCommandGuard;
        private readonly DispatcherTimer _timer;
        private Point? _origin;
        private bool _pressed;
        private bool _longPressTriggered;
        private DateTime _suppressUntilUtc;
        private bool _suppressClick;

        internal GestureState(UIElement target, Func<Window?> getOwner, Action<Window?> openSettings,
            bool installCommandGuard)
        {
            _target = target;
            _getOwner = getOwner;
            _openSettings = openSettings;
            _installCommandGuard = installCommandGuard;
            _timer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(LongPressMilliseconds)
            };
            _timer.Tick += OnLongPressElapsed;
        }

        internal void Attach()
        {
            _target.PreviewMouseRightButtonUp += OnPreviewMouseRightButtonUp;
            _target.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            _target.PreviewMouseMove += OnPreviewMouseMove;
            _target.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
            _target.PreviewTouchDown += OnPreviewTouchDown;
            _target.PreviewTouchMove += OnPreviewTouchMove;
            _target.PreviewTouchUp += OnPreviewTouchUp;
            _target.PreviewStylusDown += OnPreviewStylusDown;
            _target.MouseLeave += OnCancel;
            _target.LostMouseCapture += OnCancel;
            if (_target is FrameworkElement element)
            {
                element.Unloaded += OnCancel;
            }

            if (_installCommandGuard && _target is ButtonBase { Command: not null } button &&
                button.Command is not CommandProxy)
            {
                button.Command = new CommandProxy(this, button, button.Command);
            }
        }

        private void OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsAvailable())
            {
                return;
            }

            ResetPress();
            e.Handled = true;
            OpenSettings();
        }

        private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsAvailable())
            {
                return;
            }

            BeginPress(e.GetPosition(_target),
                isTouch: e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch);
        }

        private void OnPreviewTouchDown(object? sender, TouchEventArgs e)
        {
            if (!IsAvailable())
            {
                return;
            }

            BeginPress(e.GetTouchPoint(_target).Position, isTouch: true);
        }

        private void OnPreviewStylusDown(object sender, StylusDownEventArgs e)
        {
            if (!IsAvailable() || e.StylusDevice?.TabletDevice?.Type != TabletDeviceType.Touch)
            {
                return;
            }

            BeginPress(e.GetPosition(_target), isTouch: true);
        }

        private void BeginPress(Point position, bool isTouch)
        {
            if (_pressed)
            {
                // 触摸输入可能被提升为合成鼠标事件，保留原有计时器。
                return;
            }

            if (isTouch && InSuppressionWindow())
            {
                return;
            }

            // 新的手势永远不属于上一次长按。
            _suppressUntilUtc = default;
            _longPressTriggered = false;
            _suppressClick = false;
            _pressed = true;
            _origin = position;
            _timer.Stop();
            _timer.Start();
        }

        private void OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            CheckMove(e.GetPosition(_target));
        }

        private void OnPreviewTouchMove(object? sender, TouchEventArgs e)
        {
            CheckMove(e.GetTouchPoint(_target).Position);
        }

        private void CheckMove(Point position)
        {
            if (!_pressed || _origin is not { } origin)
            {
                return;
            }

            if (Math.Abs(position.X - origin.X) > MoveTolerance || Math.Abs(position.Y - origin.Y) > MoveTolerance)
            {
                ResetPress();
            }
        }

        private void OnLongPressElapsed(object? sender, EventArgs e)
        {
            if (!_pressed || !IsAvailable())
            {
                ResetPress();
                return;
            }

            _timer.Stop();
            _pressed = false;
            _origin = null;
            _longPressTriggered = true;
            _suppressUntilUtc = DateTime.UtcNow.AddMilliseconds(1000);
            _suppressClick = true;
            ReleasePressedState();
            _target.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(OpenSettings));
        }

        private void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            FinishPress(e);
        }

        private void OnPreviewTouchUp(object? sender, TouchEventArgs e)
        {
            FinishPress(e);
        }

        private void FinishPress(InputEventArgs e)
        {
            if (!_pressed && !_longPressTriggered && !_suppressClick)
            {
                return;
            }

            _timer.Stop();
            _pressed = false;
            _origin = null;
            if (_longPressTriggered || _suppressClick)
            {
                e.Handled = true;
                ReleasePressedState();
                _longPressTriggered = false;
                _suppressClick = false;
            }
        }

        private void OnCancel(object? sender, EventArgs e)
        {
            ResetPress();
        }

        private bool IsAvailable()
        {
            return _target.IsVisible && _target.IsEnabled;
        }

        private bool InSuppressionWindow()
        {
            return DateTime.UtcNow < _suppressUntilUtc;
        }

        private void OpenSettings()
        {
            try
            {
                _openSettings(_getOwner());
            }
            catch (Exception ex)
            {
                Log.Error("打开悬浮窗设置失败", ex);
            }
            finally
            {
                ReleasePressedState();
                _longPressTriggered = false;
                _suppressClick = false;
                _suppressUntilUtc = DateTime.UtcNow.AddMilliseconds(150);
            }
        }

        private void ResetPress()
        {
            _timer.Stop();
            _pressed = false;
            _origin = null;
        }

        private void ReleasePressedState()
        {
            if (_target.IsMouseCaptured)
            {
                _target.ReleaseMouseCapture();
            }

            _target.ReleaseAllTouchCaptures();
            if (_target.IsStylusCaptured)
            {
                _target.ReleaseStylusCapture();
            }

            if (_target is not ButtonBase { IsPressed: true } button)
            {
                return;
            }

            try
            {
                IsPressedProperty?.SetValue(button, false);
            }
            catch (Exception ex)
            {
                Log.Error("重置设置按钮按下状态失败", ex);
            }

            button.InvalidateVisual();
        }

        private bool TryConsumeSuppression()
        {
            if (!_suppressClick && !_longPressTriggered && !InSuppressionWindow())
            {
                return false;
            }

            _suppressClick = false;
            _longPressTriggered = false;
            return true;
        }

        private sealed class CommandProxy : ICommand
        {
            private readonly GestureState _state;
            private readonly ButtonBase _button;
            private readonly ICommand _inner;

            internal CommandProxy(GestureState state, ButtonBase button, ICommand inner)
            {
                _state = state;
                _button = button;
                _inner = inner;
            }

            public event EventHandler? CanExecuteChanged
            {
                add => _inner.CanExecuteChanged += value;
                remove => _inner.CanExecuteChanged -= value;
            }

            public bool CanExecute(object? parameter)
            {
                var target = (IInputElement?)_button.CommandTarget ?? _button;
                return _inner is RoutedCommand routed
                    ? routed.CanExecute(parameter, target)
                    : _inner.CanExecute(parameter);
            }

            public void Execute(object? parameter)
            {
                if (_state.TryConsumeSuppression())
                {
                    return;
                }

                var target = (IInputElement?)_button.CommandTarget ?? _button;
                if (_inner is RoutedCommand routed)
                {
                    routed.Execute(parameter, target);
                }
                else
                {
                    _inner.Execute(parameter);
                }
            }
        }
    }
}
