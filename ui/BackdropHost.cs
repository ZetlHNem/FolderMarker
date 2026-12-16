using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// 窗口材质的常驻宿主。
    ///
    /// 为什么不用 Window.SystemBackdrop 直接换：赋一个新 backdrop 会让 WinUI 先把旧目标的
    /// 控制器摘掉，那一帧窗口没有任何材质、露出窗口底色，于是"闪一下"。
    /// 这里让 Window.SystemBackdrop 只赋一次，切材质时在同一个 UI 帧内 remove 旧控制器 +
    /// add 新控制器，中间不会呈现无材质帧，所以不闪。
    ///
    /// 另一半是主题：云母/亚克力控制器默认只跟系统深浅色，应用内切深色时必须显式把
    /// SystemBackdropConfiguration.Theme 设过去，否则深色界面配亮色亚克力。
    /// </summary>
    internal sealed class BackdropHost : SystemBackdrop
    {
        /// <summary>0 云母 / 1 云母 Alt / 2 轻薄亚克力 / 3 标准亚克力 / 4 纯色（不挂控制器）</summary>
        private int _material;
        private ElementTheme _theme = ElementTheme.Default;
        private bool _suspended;

        private ICompositionSupportsSystemBackdrop _target;
        private SystemBackdropConfiguration _config;
        private MicaController _mica;
        private DesktopAcrylicController _acrylic;

        public BackdropHost(int material, ElementTheme theme)
        {
            _material = material;
            _theme = theme;
        }

        private SystemBackdropTheme BackdropTheme =>
            _theme == ElementTheme.Dark ? SystemBackdropTheme.Dark
            : _theme == ElementTheme.Light ? SystemBackdropTheme.Light
            : SystemBackdropTheme.Default;

        protected override void OnTargetConnected(
            ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);

            _target = connectedTarget;
            _config = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = BackdropTheme
            };
            Rebuild();
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
        {
            base.OnTargetDisconnected(disconnectedTarget);
            DropControllers(removeTarget: true);
            _config = null;
            _target = null;
        }

        /// <summary>切材质：原地换控制器，不碰 Window.SystemBackdrop。</summary>
        public void SetMaterial(int material)
        {
            if (_material == material) return;
            _material = material;

            // 纯色：**不摘控制器**。摘掉的那一帧窗口没有材质，会闪一下白/黑；
            // 改成让内容层铺不透明底色把它盖住，观感就是纯色，但不会出现空档帧。
            if (material == 4) return;

            Rebuild();
        }

        /// <summary>应用内切深浅色时同步（Default 表示跟系统）。</summary>
        public void SetTheme(ElementTheme theme)
        {
            if (_theme == theme) return;
            _theme = theme;
            try { if (_config != null) { _config.Theme = BackdropTheme; } } catch { }
        }

        /// <summary>隐藏管理窗口时释放合成材质控制器，显示时按当前材质恢复。</summary>
        public void Suspend()
        {
            if (_suspended) return;
            _suspended = true;
            DropControllers();
        }

        public void Resume()
        {
            if (!_suspended) return;
            _suspended = false;
            Rebuild();
        }
        /// <summary>窗口激活状态：系统会让非活动窗口的材质变淡。</summary>
        public void SetInputActive(bool active)
        {
            try { if (_config != null) { _config.IsInputActive = active; } } catch { }
        }

        private void Rebuild()
        {
            if (_target == null || _suspended) return;

            // 关键顺序：先挂新控制器、再摘旧的。
            // 反过来的话，即便两个调用在同一帧，合成器也可能在"已摘未挂"之间提交一帧，
            // 那一帧窗口没有任何材质 → 露出底色 → 肉眼就是闪一下。
            MicaController newMica = null;
            DesktopAcrylicController newAcrylic = null;
            try
            {
                switch (_material)
                {
                    case 2:
                    case 3:
                    {
                        if (!DesktopAcrylicController.IsSupported())
                        {
                            break;
                        }
                        // 亚克力这两档要**重建**，不能原地改 Kind：
                        // 原地改实测会出现 83 → 133 → 57 的亮闪（约 250ms），重建则是干净的一步跳变。
                        newAcrylic = new DesktopAcrylicController
                        {
                            Kind = _material == 2 ? DesktopAcrylicKind.Thin : DesktopAcrylicKind.Base
                        };
                        break;
                    }
                    case 4:
                        // 纯色：不挂控制器，由 RootGrid 铺主题底色
                        DropControllers();
                        return;
                    case 1:
                    case 0:
                    {
                        if (!MicaController.IsSupported())
                        {
                            break;
                        }
                        var kind = _material == 1 ? MicaKind.BaseAlt : MicaKind.Base;

                        // 云母这两档原地改 Kind：DWM 会自己做淡变（约 300ms），
                        // 重建反而会掉一帧异常暗色（实测 21.2）。
                        if (_mica != null)
                        {
                            if (_mica.Kind != kind) { _mica.Kind = kind; }
                            return;
                        }
                        newMica = new MicaController { Kind = kind };
                        break;
                    }
                }


                if (newMica != null)
                {
                    newMica.SetSystemBackdropConfiguration(_config);
                    newMica.AddSystemBackdropTarget(_target);
                }
                else if (newAcrylic != null)
                {
                    newAcrylic.SetSystemBackdropConfiguration(_config);
                    newAcrylic.AddSystemBackdropTarget(_target);
                }
                else
                {
                    // 材质不可用（远程桌面 / 关透明效果 / Win10 没 Mica）时退回云母基础档
                    if (MicaController.IsSupported())
                    {
                        newMica = new MicaController { Kind = MicaKind.Base };
                        newMica.SetSystemBackdropConfiguration(_config);
                        newMica.AddSystemBackdropTarget(_target);
                    }
                }
            }
            catch
            {
                try { newMica?.Dispose(); } catch { }
                try { newAcrylic?.Dispose(); } catch { }
                newMica = null;
                newAcrylic = null;
            }

            // 新材质已经生效，这时再把旧控制器摘掉
            DropControllers();

            _mica = newMica;
            _acrylic = newAcrylic;
        }

        private void DropControllers(bool removeTarget = false)
        {
            if (_mica != null)
            {
                // 只 Dispose 不 RemoveSystemBackdropTarget：Remove 会把 target 上的材质清掉，
                // 即使新控制器已经挂上，那一帧也会掉成一块比两端都暗的颜色（实测 21.2）。
                if (removeTarget && _target != null) { try { _mica.RemoveSystemBackdropTarget(_target); } catch { } }
                try { _mica.Dispose(); } catch { }
                _mica = null;
            }
            if (_acrylic != null)
            {
                if (removeTarget && _target != null) { try { _acrylic.RemoveSystemBackdropTarget(_target); } catch { } }
                try { _acrylic.Dispose(); } catch { }
                _acrylic = null;
            }
        }
    }
}
