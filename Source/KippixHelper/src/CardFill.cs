using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// Fills a long card list a few cards at a time, so opening it doesn't freeze the screen. What's on screen is always the
    /// start of All, in order: count, search and step through All, never the bound collection.
    /// </summary>
    internal sealed class CardFill<T> where T : class
    {
        internal const int First = 16, Slice = 8;
        private readonly ObservableCollection<T> shown;
        private readonly Func<bool?> showing;   // true: its page is up, false: another page is over it (wait), null: gone (stop)
        // ContextIdle, like the calls that place the highlight: from Background the fill held those up until the last card
        private readonly DispatcherTimer timer;
        private List<T> all = new List<T>();
        private int next;   // All[0..next) is on screen

        internal CardFill(ObservableCollection<T> list, Dispatcher ui, Func<bool?> isShowing)
        {
            shown = list;
            showing = isShowing;
            timer = new DispatcherTimer(DispatcherPriority.ContextIdle, ui);
            timer.Tick += (s, e) =>
            {
                bool? up = showing();
                if (up == null) { timer.Stop(); return; }
                if (up.Value) Fill(Slice, 0); else timer.Interval = TimeSpan.FromMilliseconds(200);
            };
        }

        internal IList<T> All { get { return all; } }

        internal void Clear()
        {
            timer.Stop();
            all = new List<T>();
            next = 0;
            shown.Clear();
        }

        /// <summary>Makes this the list, reusing the cards already on screen. first: new cards to add straight away.</summary>
        internal void Show(List<T> target, int first)
        {
            var keep = new HashSet<T>(target);
            for (int i = shown.Count - 1; i >= 0; i--)
                if (!keep.Contains(shown[i])) shown.RemoveAt(i);
            all = target;
            next = 0;
            Fill(first, 0);
        }

        internal void Append(List<T> more)
        {
            bool filling = next < all.Count;
            all.AddRange(more);
            if (filling) timer.Start(); else Fill(First, 0);
        }

        internal void RemoveAt(int index)
        {
            all.RemoveAt(index);
            if (index >= next) return;
            next--;
            shown.RemoveAt(index);
        }

        /// <summary>Puts everything up to this card (and the rows after it) on screen now. True when cards were added.</summary>
        internal bool Through(T item)
        {
            int index = all.IndexOf(item);
            if (index < next) return false;
            Fill(0, index + 1 + Slice);
            return true;
        }

        /// <summary>Adds up to budget new cards, and in any case the first `through` of the list.</summary>
        private void Fill(int budget, int through)
        {
            for (; next < all.Count; next++)
            {
                if (next < shown.Count && ReferenceEquals(shown[next], all[next])) continue;
                int at = shown.IndexOf(all[next]);
                if (at >= 0) { shown.Move(at, next); continue; }
                if (budget-- <= 0 && next >= through) break;
                shown.Insert(next, all[next]);
            }
            while (shown.Count > next) shown.RemoveAt(shown.Count - 1);
            if (next >= all.Count) { timer.Stop(); return; }
            timer.Interval = TimeSpan.FromMilliseconds(10);
            timer.Start();
        }
    }
}
