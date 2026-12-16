namespace FolderMarker.WinUI3.Services
{
    /// <summary>Small pure policy for deciding whether the resident manager can be hidden or exited.</summary>
    internal static class ManagerWindowPolicy
    {
        internal static bool ShouldHideOnClose(bool trayVisible, bool watchBusy, bool shuttingDown) =>
            !shuttingDown && (trayVisible || watchBusy);

        internal static bool ShouldShutdown(bool managerVisible, bool trayVisible, bool watchBusy, bool shuttingDown) =>
            !shuttingDown && !managerVisible && !trayVisible && !watchBusy;
    }
}
