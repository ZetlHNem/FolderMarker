using System;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// Opt-in, process-local notifications for the manager window. Call Show from
    /// any thread. No host means no delivery, buffering, or window activation.
    /// </summary>
    public static class AppNotifications
    {
        private static readonly object Gate = new();
        private static Registration _current;

        /// <summary>Show a transient notification using the manager's shared stack.</summary>
        public static void Show(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            Registration host;
            lock (Gate) host = _current;
            if (host == null) return;
            try
            {
                host.Dispatch(() =>
                {
                    // Queued work belongs to this host, never a reopened window.
                    lock (Gate) { if (_current != host) return; }
                    try { host.Display(message); }
                    catch (Exception ex) { host.Report(ex); }
                });
            }
            catch (Exception ex) { host.Report(ex); }
        }

        // The visual host supplies a UI dispatcher; the service itself has no WinUI
        // dependency and can be tested without settings, windows, or installed state.
        internal static IDisposable Attach(Func<Action, bool> dispatch, Action<string> display,
            Action<Exception> reportError = null)
        {
            ArgumentNullException.ThrowIfNull(dispatch);
            ArgumentNullException.ThrowIfNull(display);
            var host = new Registration(dispatch, display, reportError);
            lock (Gate) _current = host;
            return host;
        }

        private sealed class Registration : IDisposable
        {
            internal readonly Func<Action, bool> Dispatch;
            internal readonly Action<string> Display;
            private readonly Action<Exception> _reportError;

            internal Registration(Func<Action, bool> dispatch, Action<string> display, Action<Exception> reportError)
            {
                Dispatch = dispatch;
                Display = display;
                _reportError = reportError;
            }

            internal void Report(Exception exception)
            {
                try { _reportError?.Invoke(exception); }
                catch { /* Feedback must never turn a completed operation into a failure. */ }
            }

            public void Dispose()
            {
                lock (Gate) { if (_current == this) _current = null; }
            }
        }
    }
}
