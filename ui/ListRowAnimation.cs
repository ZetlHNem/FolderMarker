#if FM_WINUI3
using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 一组行的高度动画句柄。逐行钉住 Height 后，ItemsStackPanel 每帧重排，
    /// 下面的行自然顺位滑动——和抽屉「框和内容一起动」是同一个观感。
    /// 必须持有句柄：Storyboard 被 GC 掉动画会停在中途。
    /// </summary>
    internal sealed class RowAnimHandle
    {
        private readonly List<RowState> _rows = new List<RowState>();
        internal Storyboard Storyboard;
        /// <summary>收起动画收尾要做的事（删行）。Stop() 不触发 Completed，取消时得手动补。</summary>
        internal Action OnCompleted;
        private bool _restored;

        private sealed class RowState
        {
            public ListViewItem Row;
            public double MinHeight;
        }

        internal void Track(ListViewItem row)
        {
            _rows.Add(new RowState { Row = row, MinHeight = row.MinHeight });
        }

        public void Cancel()
        {
            try { if (Storyboard != null) { Storyboard.Stop(); Storyboard = null; } } catch { }
            // Stop() 不会触发 Completed：折叠的收尾（把行从组里删掉）必须在这儿补上，
            // 否则组头箭头已收起、行却还挂在列表里，筛选一次才突然消失
            var done = OnCompleted;
            OnCompleted = null;
            try { done?.Invoke(); } catch { }
            Restore();
        }

        /// <summary>把行容器还原成布局自然尺寸，回收复用才不会带着钉死的高度/裁剪。</summary>
        internal void Restore()
        {
            if (_restored) return;
            _restored = true;
            foreach (var s in _rows)
            {
                try
                {
                    s.Row.Height = double.NaN;
                    s.Row.MinHeight = s.MinHeight;
                    s.Row.Opacity = 1;
                    s.Row.Clip = null;
                }
                catch { }
            }
            _rows.Clear();
        }
    }

    /// <summary>
    /// 清单行的展开/收起动画：和抽屉同一套 iOS cubic-bezier(0.2,0,0.2,1)
    /// （24 段关键帧 + 系统动画调度），展开 300ms / 收起 200ms。
    ///
    /// 高度用 Storyboard 驱动 ListViewItem 的 Height（dependent animation），
    /// 容器跟着变矮，ItemsStackPanel 每帧重排，后面的行就顺位滑上去了。
    /// 行内容比容器高（模板里 Grid 固定 44），所以同时给容器挂一个
    /// 带 ScaleY 的矩形裁剪，让内容从下往上被裁掉，而不是溢出到下一行上。
    /// </summary>
    internal static class ListRowAnimation
    {
        private const int Steps = 20;
        public const int ExpandMs = 220;
        public const int CollapseMs = 200;

        public static RowAnimHandle Expand(IList<ListViewItem> rows, int durationMs = ExpandMs,
            Action onCompleted = null, double naturalHeight = 0)
            => Run(rows, true, durationMs, onCompleted, naturalHeight);

        /// <summary>收起：动画到位后才回调（此时行还是 0 高，删掉不会跳），再还原容器。</summary>
        public static RowAnimHandle Collapse(IList<ListViewItem> rows, int durationMs = CollapseMs,
            Action onCompleted = null)
            => Run(rows, false, durationMs, onCompleted, 0);

        private static RowAnimHandle Run(IList<ListViewItem> rows, bool expand, int durationMs,
            Action onCompleted, double naturalHeight)
        {
            var handle = new RowAnimHandle();
            var sb = new Storyboard();

            foreach (var row in rows)
            {
                if (row == null) continue;
                double width = row.ActualWidth > 0 ? row.ActualWidth : 4000;

                // 刚实例化的容器可能还没测量（ActualHeight=0）：先手动量一次拿自然高度，
                // 不然会被当成「没有高度」跳过，展开就变成瞬间出现。
                // 展开时容器可能还停在 0 高（行高是数据驱动的），量出来只有 MinHeight，
                // 所以由调用方给出真实行高；收起时容器就是真实高度，直接量。
                double natural = naturalHeight > 0 ? naturalHeight : row.ActualHeight;
                if (double.IsNaN(natural) || natural <= 0)
                {
                    try
                    {
                        row.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
                        natural = row.DesiredSize.Height;
                    }
                    catch { }
                }
                if (double.IsNaN(natural) || natural <= 0) continue;

                double fromH = expand ? 0 : natural;
                double toH = expand ? natural : 0;

                // 容器默认有 MinHeight（触屏样式里是 44），不放开就压不到 0
                var clipScale = new ScaleTransform { ScaleY = 1, CenterX = 0, CenterY = 0 };
                row.Clip = new RectangleGeometry
                {
                    Rect = new Windows.Foundation.Rect(0, 0, width, natural),
                    Transform = clipScale
                };

                handle.Track(row);
                row.MinHeight = 0;
                row.Height = fromH;
                row.Opacity = expand ? 0 : 1;

                // 高度：框和内容一起动
                var heightAnim = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = true };
                for (int i = 0; i <= Steps; i++)
                {
                    double p = i / (double)Steps;
                    heightAnim.KeyFrames.Add(new LinearDoubleKeyFrame
                    {
                        KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * p)),
                        Value = fromH + (toH - fromH) * DrawerAnimation.IosBezier(p)
                    });
                }
                Storyboard.SetTarget(heightAnim, row);
                Storyboard.SetTargetProperty(heightAnim, "Height");
                sb.Children.Add(heightAnim);

                // 裁剪：跟着高度一起收（变换动画走合成层，不额外加重排）
                var clipAnim = new DoubleAnimationUsingKeyFrames();
                for (int i = 0; i <= Steps; i++)
                {
                    double p = i / (double)Steps;
                    clipAnim.KeyFrames.Add(new LinearDoubleKeyFrame
                    {
                        KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * p)),
                        Value = 1 - (1 - (toH / natural)) * DrawerAnimation.IosBezier(p)
                    });
                }
                Storyboard.SetTarget(clipAnim, clipScale);
                Storyboard.SetTargetProperty(clipAnim, "ScaleY");
                sb.Children.Add(clipAnim);

                // 透明度跟抽屉保持一致：展开时内容随高度一起淡入（同一条 iOS 曲线），
                // 收起时不淡出——内容靠裁剪被切掉，比整块变淡更自然。
                // 之前把淡入推迟到七成高，只有一行时前半程完全空白，看起来就是「一瞬」。
                var fade = new DoubleAnimationUsingKeyFrames();
                if (expand)
                {
                    // 淡入跟「高度的立方」挂钩，而不是跟时间线性：行只有几像素高时，
                    // 露出来的是复选框上沿 + 文字的半截，一排小方框弧线看着就是闪。
                    // 让它长到六成以上才真正看得见内容；这段只有 200 出头毫秒，不会变成「突然出现」。
                    int fadeMs = Math.Max(60, durationMs - 60);
                    for (int i = 0; i <= Steps; i++)
                    {
                        double p = i / (double)Steps;
                        double h = DrawerAnimation.IosBezier(p);
                        fade.KeyFrames.Add(new LinearDoubleKeyFrame
                        {
                            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(fadeMs * p)),
                            Value = h * h * h
                        });
                    }
                }
                else
                {
                    // 收起的前半段不淡出：内容跟着框被裁掉，才像抽屉。
                    // 但行压到二十来像素时，露出来的只剩复选框上沿和文字的半截，
                    // 那一列残片很脏，所以在行高过半之前就淡干净。
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = 1 });
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * 0.22)), Value = 0.95 });
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * 0.46)), Value = 0.3 });
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs * 0.62)), Value = 0 });
                    fade.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs)), Value = 0 });
                }
                Storyboard.SetTarget(fade, row);
                Storyboard.SetTargetProperty(fade, "Opacity");
                sb.Children.Add(fade);
            }
            if (sb.Children.Count == 0) return handle;

            handle.Storyboard = sb;
            sb.Completed += (s, e) =>
            {
                try { if (onCompleted != null) { onCompleted(); } }
                catch { }
                finally { handle.Restore(); }
            };
            sb.Begin();

            return handle;
        }
    }
}
#endif
