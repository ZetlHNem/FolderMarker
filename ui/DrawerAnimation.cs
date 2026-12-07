#if FM_WINUI3
using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 抽屉动画句柄：持有 Storyboard 防 GC（Begin 后被回收动画会停住）。
    /// </summary>
    internal sealed class DrawerAnimHandle
    {
        internal Storyboard Storyboard;
        public void Cancel()
        {
            try { if (Storyboard != null) { Storyboard.Stop(); Storyboard = null; } } catch { }
        }
    }

    /// <summary>
    /// 抽屉展开/收起动画：Storyboard 动画 Height（系统动画调度器驱动，框和内容一起动），
    /// 配 Opacity 淡入和箭头字形切换。
    ///
    /// 为什么不用 Composition clip：clip 只裁文本、卡片边框 Height 一次到位，
    /// 看起来是「框先撑开、内容慢慢填」——不是苹果那种整个 view 的 bounds 一起动。
    /// 为什么不用 DispatcherTimer 手动 Lerp：每帧在 UI 线程改 Height 触发整页重排，掉帧。
    /// Storyboard 的 dependent animation 由系统按合成帧调度， smoother。
    ///
    /// 曲线：iOS UIView 默认 cubic-bezier(0.2,0,0.2,1) 用 24 段关键帧采样，
    /// 起手短加速、中段顺滑、收尾柔和（展开 300ms / 收起 200ms）。
    /// </summary>
    internal static class DrawerAnimation
    {
        private const int ExpandMs = 300;
        private const int CollapseMs = 200;

        public static DrawerAnimHandle Toggle(FrameworkElement content, bool expand,
            DrawerAnimHandle previous, UIElement chevron = null, double expandedRotation = 180)
        {
            try { if (previous != null) { previous.Cancel(); } } catch { }

            // 量出展开后的真实高度（先可见、Height 交给自然布局）
            content.Visibility = Visibility.Visible;
            content.Height = double.NaN;
            content.UpdateLayout();
            double fullH = content.DesiredSize.Height;
            if (double.IsNaN(fullH) || fullH <= 0) { fullH = content.ActualHeight; }
            if (double.IsNaN(fullH) || fullH <= 0)
            {
                // 页面还没布局好：直接落最终状态
                content.Height = double.NaN;
                content.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                content.Opacity = 1;
                SetChevron(chevron, expand);
                return null;
            }

            double fromH = expand ? 0 : fullH;
            double toH = expand ? fullH : 0;
            content.Height = fromH;
            content.Opacity = expand ? 0 : 1;
            int duration = expand ? ExpandMs : CollapseMs;

            var sb = new Storyboard();

            // 高度：框和内容一起动。用 24 段关键帧拟合 iOS cubic-bezier(0.2,0,0.2,1)——
            // Storyboard 系统调度（不掉帧），曲线又比 CubicEase 一路刹车灵动。
            var heightAnim = new DoubleAnimationUsingKeyFrames
            {
                EnableDependentAnimation = true
            };
            const int steps = 24;
            for (int i = 0; i <= steps; i++)
            {
                double progress = i / (double)steps;
                double eased = IosBezier(progress);
                heightAnim.KeyFrames.Add(new LinearDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration * progress)),
                    Value = fromH + (toH - fromH) * eased
                });
            }
            Storyboard.SetTarget(heightAnim, content);
            Storyboard.SetTargetProperty(heightAnim, "Height");
            sb.Children.Add(heightAnim);

            // 展开时淡入（收起不淡出，内容随高度被裁掉更自然）
            if (expand)
            {
                var fade = new DoubleAnimationUsingKeyFrames();
                int fadeMs = duration - 40;
                for (int i = 0; i <= steps; i++)
                {
                    double progress = i / (double)steps;
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame
                    {
                        KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(fadeMs * progress)),
                        Value = IosBezier(progress)
                    });
                }
                Storyboard.SetTarget(fade, content);
                Storyboard.SetTargetProperty(fade, "Opacity");
                sb.Children.Add(fade);
            }

            // 箭头：直接切 Glyph（旋转 E76C 会变成左箭头）
            SetChevron(chevron, expand);

            sb.Completed += (s, e) =>
            {
                try
                {
                    content.Height = double.NaN;   // 交还 Auto，内容以后变化不被钉死
                    content.Opacity = 1;
                    content.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                }
                catch { }
            };

            var handle = new DrawerAnimHandle { Storyboard = sb };
            sb.Begin();
            return handle;
        }

        /// <summary>iOS UIView 默认曲线 cubic-bezier(0.2,0,0.2,1)：牛顿迭代解 x(t)=进度，返回 y(t)。</summary>
        internal static double IosBezier(double progress)
        {
            const double x1 = 0.2, y1 = 0.0, x2 = 0.2, y2 = 1.0;
            if (progress <= 0) { return 0; }
            if (progress >= 1) { return 1; }
            double t = progress;
            for (int i = 0; i < 6; i++)
            {
                double x = Bezier(t, x1, x2) - progress;
                double dx = BezierSlope(t, x1, x2);
                if (Math.Abs(dx) < 1e-6) { break; }
                t -= x / dx;
                if (t < 0) { t = 0; } else if (t > 1) { t = 1; }
            }
            return Bezier(t, y1, y2);
        }

        private static double Bezier(double t, double p1, double p2)
        {
            double u = 1 - t;
            return 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t;
        }

        private static double BezierSlope(double t, double p1, double p2)
        {
            double u = 1 - t;
            return 3 * u * u * p1 + 6 * u * t * (p2 - p1) + 3 * t * t * (1 - p2);
        }

        private static void SetChevron(UIElement chevron, bool expanded)
        {
            var fontIcon = chevron as FontIcon;
            if (fontIcon != null) { fontIcon.Glyph = expanded ? "\uE70E" : "\uE76C"; }
        }
    }
}
#endif
