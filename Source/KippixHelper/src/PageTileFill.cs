using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// The pages' covers, put on screen a few at a time so opening a long page doesn't freeze it. On screen: the start of All,
    /// then any tiles kept from the list before it. Count, search and index All, never the bound collection.
    /// </summary>
    internal sealed class PageTileFill
    {
        internal const int First = 36, Slice = 12;   // (First: what a screen shows and a row more)
        private const int Ahead = 24;                // more than the widest screen has in a row: the row below is there in full
        private readonly ObservableCollection<PageTile> shown;
        private readonly Action<List<PageTile>> later;   // tiles added after Show / Add: they still need their pictures
        private DispatcherTimer timer;   // (made on first use: Kippix has no dispatcher yet when the lists are made)
        private List<PageTile> all = new List<PageTile>();
        private int next;   // All[0..next) is on screen; after it only kept tiles, in All's order
        private volatile int version;

        internal PageTileFill(ObservableCollection<PageTile> list, Action<List<PageTile>> addedLater)
        {
            shown = list;
            later = addedLater;
        }

        internal IList<PageTile> All { get { return all.AsReadOnly(); } }

        /// <summary>Another number once the tiles were cleared or their page was left (read on any thread).</summary>
        internal int Version { get { return version; } }

        /// <summary>The page is gone: nothing more is added.</summary>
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

        /// <summary>One more at the end, straight away (short lists).</summary>
        internal void Add(PageTile tile)
        {
            all.Add(tile);
            if (next == all.Count - 1) Fill(1, 0);
        }

        /// <summary>Makes this the list; tiles already on screen stay. Everything up to `focused` is there at once, so it isn't pushed along later.</summary>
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
            shown.Remove(all[index]);   // (also a kept tile the fill hasn't reached)
            all.RemoveAt(index);
            if (index < next) next--;
        }

        /// <summary>Puts everything up to this tile and the row below it on screen now. True when it had to.</summary>
        internal bool Through(PageTile tile)
        {
            if (tile == null || next >= all.Count) return false;
            int index = all.IndexOf(tile);
            int through = Math.Min(all.Count, index + 1 + Ahead);
            if (index < 0 || through <= next) return false;
            later(Fill(0, through));
            return true;
        }

        /// <summary>Adds up to budget tiles, and in any case the first `through` of the list. Returns the ones added.</summary>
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
                // ApplicationIdle: after the calls that place the highlight and Playnite's covers (both ContextIdle), never before them
                timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (s, e) => later(Fill(Slice, 0));
            }
            timer.Start();
        }
    }
}
