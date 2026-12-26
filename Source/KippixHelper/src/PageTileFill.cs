using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace KippixHelper
{
    internal sealed class PageTileFill
    {
        internal const int First = 36, Slice = 12;
        private const int Ahead = 24;   // more than the widest screen has in a row
        private readonly ObservableCollection<PageTile> shown;
        private readonly Action<List<PageTile>> later;
        private DispatcherTimer timer;   // made on first use: no dispatcher yet when the lists are made
        private List<PageTile> all = new List<PageTile>();
        private int next;
        private volatile int version;

        internal PageTileFill(ObservableCollection<PageTile> list, Action<List<PageTile>> addedLater)
        {
            shown = list;
            later = addedLater;
        }

        internal IList<PageTile> All { get { return all.AsReadOnly(); } }

        internal int Version { get { return version; } }

        internal void Stop()
        {
            if (timer != null) timer.Stop();
            version++;
        }

        internal void Clear()
        {
            Stop();
            all = new List<PageTile>();
            next = 0;
            shown.Clear();
        }

        internal void Add(PageTile tile)
        {
            all.Add(tile);
            if (next == all.Count - 1) Fill(1, 0);
        }

        internal void Show(List<PageTile> target, PageTile focused)
        {
            var keep = new HashSet<PageTile>(target);
            for (int i = shown.Count - 1; i >= 0; i--)
                if (!keep.Contains(shown[i])) shown.RemoveAt(i);
            var kept = new HashSet<PageTile>(shown);
            int at = 0;
            foreach (var tile in target)
            {
                if (!kept.Remove(tile)) continue;
                if (!ReferenceEquals(shown[at], tile)) shown.Move(shown.IndexOf(tile), at);
                at++;
            }
            all = target;
            next = 0;
            int focus = focused != null ? all.IndexOf(focused) : -1;
            Fill(First, focus < 0 ? 0 : focus + 1 + Ahead);
        }

        internal void RemoveAt(int index)
        {
            shown.Remove(all[index]);
            all.RemoveAt(index);
            if (index < next) next--;
        }

        internal bool Through(PageTile tile)
        {
            if (tile == null || next >= all.Count) return false;
            int index = all.IndexOf(tile);
            int through = Math.Min(all.Count, index + 1 + Ahead);
            if (index < 0 || through <= next) return false;
            later(Fill(0, through));
            return true;
        }

        private List<PageTile> Fill(int budget, int through)
        {
            var added = new List<PageTile>();
            for (; next < all.Count; next++)
            {
                if (next < shown.Count && ReferenceEquals(shown[next], all[next])) continue;
                if (budget-- <= 0 && next >= through) break;
                shown.Insert(next, all[next]);
                added.Add(all[next]);
            }
            if (next < all.Count) StartTimer(); else if (timer != null) timer.Stop();
            return added;
        }

        private void StartTimer()
        {
            if (timer == null)
            {
                // ApplicationIdle: must run after highlight placement and Playnite's covers (both ContextIdle)
                timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (s, e) => later(Fill(Slice, 0));
            }
            timer.Start();
        }
    }
}
