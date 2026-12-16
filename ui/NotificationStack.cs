using System;
using System.Collections.Generic;
using System.Linq;
using FolderMarker.WinUI3.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// Bottom-anchored stack, hosted above the manager's navigation frame. Inspired by Sonner's collapsed-card state
    /// model (https://github.com/emilkowalski/sonner), implemented with native WinUI.
    /// </summary>
    public sealed class NotificationStack : Canvas
    {
        private const double AnchorHeight = 44;
        private const int MotionMs = 400;
        private sealed class Card
        {
            internal InfoBar Bar;
            internal FrameworkElement Content;
            internal CompositeTransform Transform;
            internal Storyboard Motion;
            internal (double Y, double Scale, double Opacity, double Height, double ContentOpacity)? LayoutTarget;
        }

        private readonly NotificationStackModel _model = new();
        private readonly Dictionary<NotificationStackModel.Notice, Card> _cards = new();
        private readonly DispatcherTimer _expiryTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private UIElement _shadowReceiver;
        private bool _updatingLayout;
        private IDisposable _serviceRegistration;
        public Style CardStyle { get; set; }
        /// <summary>Only the manager's persistent host registers the global entry point.</summary>
        public bool IsGlobalHost { get; set; }

        public NotificationStack()
        {
            IsHitTestVisible = false;
            SizeChanged += (s, e) => { if (!_updatingLayout) Reflow(AnimationsEnabled()); };
            Loaded += (s, e) => Activate();
            Unloaded += (s, e) => Deactivate();
            _expiryTimer.Tick += OnExpiryTick;
        }

        internal void SetShadowReceiver(UIElement receiver) => _shadowReceiver = receiver;

        internal void Activate()
        {
            if (!IsGlobalHost || _serviceRegistration != null) return;
            var dispatcher = DispatcherQueue;
            _serviceRegistration = AppNotifications.Attach(action =>
            {
                if (dispatcher.HasThreadAccess) { action(); return true; }
                return dispatcher.TryEnqueue(() => action());
            }, Push, ex => App.LogCrash("AppNotification", ex));
        }
        internal void Deactivate()
        {
            _serviceRegistration?.Dispose();
            _serviceRegistration = null;
            Clear();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            // Canvas children have explicit widths, but may extend above this fixed
            // anchor. Neither text wrapping nor animated Height moves the whole stack.
            double width = double.IsInfinity(availableSize.Width) ? 380 : Math.Min(380, availableSize.Width);
            width = Math.Max(0, width);
            foreach (var card in _cards.Values)
                if (card.Bar.Width != width) card.Bar.Width = width;
            base.MeasureOverride(new Size(width, AnchorHeight));
            return new Size(width, AnchorHeight);
        }

        internal void Push(string message)
        {
            if (!IsLoaded) return;
            // Initial top sits below the bottom anchor, not at its final position.
            var transform = new CompositeTransform { TranslateY = AnchorHeight };
            var bar = new InfoBar
            {
                Style = CardStyle,
                Severity = InfoBarSeverity.Success,
                IsClosable = false,
                Message = message,
                Opacity = 0,
                Width = ActualWidth > 0 ? ActualWidth : 380,
                Height = AnchorHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Point(0.5, 0),
                RenderTransform = transform,
            };
            var shadow = new ThemeShadow();
            if (_shadowReceiver != null) shadow.Receivers.Add(_shadowReceiver);
            bar.Shadow = shadow;
            // Keep shadow elevation stable; depth is paint order + transform, not a
            // synchronous change in the entire stack's shadow geometry.
            bar.Translation = new System.Numerics.Vector3(0, 0, 8);
            bar.SizeChanged += OnCardSizeChanged;

            _updatingLayout = true;
            try
            {
                var notice = _model.Push(message, Environment.TickCount64, out var evicted);
                // Remove before adding: even the fading visuals never exceed five.
                if (evicted != null) RemoveVisual(evicted);
                var card = new Card { Bar = bar, Transform = transform };
                _cards.Add(notice, card);
                Children.Add(bar);
                bar.IsOpen = true;
                bar.ApplyTemplate();
                UpdateLayout();
                card.Content = FindContent(bar) ?? throw new InvalidOperationException("NotificationContent template part missing");
                UpdateClip(bar);
            }
            finally { _updatingLayout = false; }
            Reflow(animate: AnimationsEnabled());
            _expiryTimer.Start();
        }

        private static bool AnimationsEnabled()
        {
            try { return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; }
            catch { return false; }
        }

        private void OnCardSizeChanged(object sender, SizeChangedEventArgs args)
        {
            // Animated height only updates the local clip. It is not a request to
            // remeasure or retarget all the other cards every frame.
            if (sender is InfoBar bar) UpdateClip(bar);
        }

        private static void UpdateClip(InfoBar bar)
        {
            bar.Clip = new RectangleGeometry { Rect = new Rect(0, 0, bar.ActualWidth, bar.ActualHeight) };
        }

        private static FrameworkElement FindContent(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element && element.Name == "NotificationContent") return element;
                var found = FindContent(child);
                if (found != null) return found;
            }
            return null;
        }

        private void Reflow(bool animate)
        {
            if (_model.Items.Count == 0) return;
            if (!_cards.TryGetValue(_model.Items[^1], out var front)) return;
            if (front.Content == null) return;
            // Measure unscaled foreground, not GetBoundingClientRect/animated height.
            // All shells share the front's natural height, including wrapped messages.
            front.Content.Measure(new Size(Math.Max(0, front.Bar.Width - 2), double.PositiveInfinity));
            double height = Math.Ceiling(Math.Max(AnchorHeight, front.Content.DesiredSize.Height + 2));
            for (int i = 0; i < _model.Items.Count; i++)
            {
                var notice = _model.Items[i];
                if (!_cards.TryGetValue(notice, out var card)) continue;
                int depth = _model.Items.Count - 1 - i;
                if (Canvas.GetZIndex(card.Bar) != i) Canvas.SetZIndex(card.Bar, i);
                if (notice.Closing) continue; // Never cancel a pending removal on resize/new arrivals.
                var layout = NotificationStackModel.Layout(depth);
                double y = AnchorHeight - height + layout.Y;
                double contentOpacity = depth == 0 ? 1 : 0;
                var target = (y, layout.Scale, layout.Opacity, height, contentOpacity);
                // A measurement callback is not a new animation request. In particular,
                // leave an in-flight entrance/reposition alone when its goal is unchanged.
                if (card.LayoutTarget == target) continue;
                card.LayoutTarget = target;
                Move(notice, card, y, layout.Scale, layout.Opacity, height, contentOpacity,
                    animate ? MotionMs : 0);
            }
        }

        private void OnExpiryTick(object sender, object args)
        {
            bool animate = AnimationsEnabled();
            foreach (var notice in _model.Expired(Environment.TickCount64))
            {
                if (!_model.BeginClose(notice) || !_cards.TryGetValue(notice, out var card)) continue;
                Move(notice, card, card.Transform.TranslateY + 12, card.Transform.ScaleX, 0,
                    card.Bar.Height, card.Content.Opacity, animate ? 200 : 0, () =>
                    {
                        if (!_model.Remove(notice)) return;
                        _updatingLayout = true;
                        try { RemoveVisual(notice); UpdateLayout(); }
                        finally { _updatingLayout = false; }
                        Reflow(AnimationsEnabled());
                        if (_model.Items.Count == 0) _expiryTimer.Stop();
                    });
            }
        }

        private static void StopMotion(Card card)
        {
            var previous = card.Motion;
            card.Motion = null;
            previous?.Stop();
        }

        private void Move(NotificationStackModel.Notice notice, Card card,
            double y, double scale, double opacity, double height, double contentOpacity,
            int milliseconds, Action completed = null)
        {
            // Capture animated values before stopping; retarget from the current frame.
            double fromY = card.Transform.TranslateY, fromScaleX = card.Transform.ScaleX,
                fromScaleY = card.Transform.ScaleY, fromOpacity = card.Bar.Opacity,
                fromHeight = card.Bar.Height, fromContentOpacity = card.Content.Opacity;
            // Freeze the current displayed values *under* the outgoing animation before
            // stopping it. Never publish the destination while a new animation starts.
            card.Transform.TranslateY = fromY;
            card.Transform.ScaleX = fromScaleX;
            card.Transform.ScaleY = fromScaleY;
            card.Bar.Opacity = fromOpacity;
            card.Bar.Height = fromHeight;
            card.Content.Opacity = fromContentOpacity;
            StopMotion(card);
            void CommitTarget()
            {
                card.Transform.TranslateY = y;
                card.Transform.ScaleX = card.Transform.ScaleY = scale;
                card.Bar.Opacity = opacity;
                card.Bar.Height = height;
                card.Content.Opacity = contentOpacity;
            }
            if (milliseconds == 0) { CommitTarget(); completed?.Invoke(); return; }

            var storyboard = new Storyboard();
            void Add(DependencyObject target, string property, double from, double to)
            {
                if (Math.Abs(from - to) < 0.0001) return;
                var animation = new DoubleAnimation
                {
                    From = from, To = to,
                    Duration = new Duration(TimeSpan.FromMilliseconds(milliseconds)),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    EnableDependentAnimation = property == "Height"
                };
                Storyboard.SetTarget(animation, target);
                Storyboard.SetTargetProperty(animation, property);
                storyboard.Children.Add(animation);
            }
            Add(card.Transform, "TranslateY", fromY, y);
            Add(card.Transform, "ScaleX", fromScaleX, scale);
            Add(card.Transform, "ScaleY", fromScaleY, scale);
            Add(card.Bar, "Opacity", fromOpacity, opacity);
            Add(card.Bar, "Height", fromHeight, height);
            Add(card.Content, "Opacity", fromContentOpacity, contentOpacity);
            if (storyboard.Children.Count == 0) { CommitTarget(); completed?.Invoke(); return; }
            storyboard.Completed += (s, e) =>
            {
                // Unload, eviction and retargeting invalidate the old completion callback.
                if (!_cards.TryGetValue(notice, out var current) || current != card || card.Motion != storyboard) return;
                // Commit while the clock still holds its final frame, then release it.
                CommitTarget();
                StopMotion(card);
                completed?.Invoke();
            };
            card.Motion = storyboard;
            storyboard.Begin();
        }

        private void RemoveVisual(NotificationStackModel.Notice notice)
        {
            if (!_cards.Remove(notice, out var card)) return;
            StopMotion(card);
            card.Bar.SizeChanged -= OnCardSizeChanged;
            card.Bar.IsOpen = false;
            Children.Remove(card.Bar);
        }

        private void Clear()
        {
            _expiryTimer.Stop();
            _model.Clear();
            foreach (var notice in _cards.Keys.ToArray()) RemoveVisual(notice);
        }
    }
}
