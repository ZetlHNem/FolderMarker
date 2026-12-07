using System;
using System.Collections.Generic;
using System.Linq;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>Bounded, oldest-first queue. Time is supplied by a monotonic UI clock.</summary>
    internal sealed class NotificationStackModel
    {
        internal const int Capacity = 5;
        internal const int LifetimeMs = 2500;

        internal sealed class Notice
        {
            internal string Message { get; }
            internal long ExpiresAt { get; }
            internal bool Closing { get; set; }
            internal Notice(string message, long now)
            {
                Message = message;
                ExpiresAt = now + LifetimeMs;
            }
        }

        private readonly List<Notice> _items = new();
        internal IReadOnlyList<Notice> Items => _items;

        internal Notice Push(string message, long now, out Notice evicted)
        {
            evicted = null;
            if (_items.Count == Capacity)
            {
                evicted = _items[0];
                _items.RemoveAt(0);
            }
            var notice = new Notice(message, now);
            _items.Add(notice);
            return notice;
        }

        internal Notice[] Expired(long now) => _items.Where(n => !n.Closing && n.ExpiresAt <= now).ToArray();
        internal bool BeginClose(Notice notice)
        {
            if (!_items.Contains(notice) || notice.Closing) return false;
            notice.Closing = true;
            return true;
        }
        internal bool Remove(Notice notice) => _items.Remove(notice);
        internal void Clear() => _items.Clear();

        // All cards overlap: increasing depth means farther up, smaller, and behind.
        internal static (double Y, double Scale, double Opacity) Layout(int depth)
        {
            if (depth < 0 || depth >= Capacity) throw new ArgumentOutOfRangeException(nameof(depth));
            // Sonner-style collapsed stack: opaque shells; content fades separately.
            return (-14 * depth, 1 - 0.05 * depth, 1);
        }
    }
}
