using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KippixHelper
{
    internal enum FilterKey { Up, Down, Left, Right, A, B, X, Y, LB, RB, LT, RT, View, StickUp, StickDown }
    internal enum FilterZone { Groups, Values, Games }
    internal enum FilterTapKind { None, Group, Row, Label, ClearAll, Count, More, Hint, Cover, Field }
    // Opened also comes when the presses are back from the covers; after Closed the covers have them, unless HasPresses
    [Flags] internal enum FilterDid { Nothing = 0, Look = 1, Filter = 2, Top = 4, Opened = 8, Closed = 16, ToGames = 32, Search = 64, SearchEnd = 128, ToTopBar = 256, Scroll = 512 }

    internal struct FilterRow
    {
        public string Name, Count;
        public byte State;
        public bool Box, Dot, Under, Lit, Dim, Small;
    }

    internal sealed class FilterMenu
    {
        public const FilterSort StartSort = FilterSort.Relevance;

        private static readonly string[] SortIds = Enum.GetNames(typeof(FilterSort));
        private static readonly FilterKey[] HintKeys = { FilterKey.LB, FilterKey.RB, FilterKey.A, FilterKey.B, FilterKey.Y, FilterKey.X, FilterKey.View };

        private struct Place { public string Id; public int Row; }

        private readonly Func<string, string, string> say;
        private readonly Dictionary<string, Place> at = new Dictionary<string, Place>();
        private readonly Dictionary<string, int> tops = new Dictionary<string, int>();
        private readonly List<FilterValue> shown = new List<FilterValue>();
        private List<FilterValue> list = new List<FilterValue>(), found;
        private string foundText, kept;
        private int fromGroup, fullRows = 14;
        private FilterZone fromZone;
        private bool runs, still, had, wasOpen, wasTyping;
        private FilterDid did;

        private string[] sortNames = new string[0], numbers = new string[0], pluses = new string[0];
        private string[][] sortWays = new string[0][];
        private string sortBy, sortedBy, oneGame, manyGames;
        private string filter, category, open, close, back, select, deselect, shuffleAgain, exclude, dontExclude, remove, clearAll, removeFilter, searchTags, type, done, space, delete;

        public FilterMenu(Func<string, string, string> say)
        {
            this.say = say ?? ((key, english) => english);
            Q = FilterQuery.Empty;
            Order = new int[0];
            Labels = new List<FilterLabel>();
            Zone = FilterZone.Games;
            CountText = "";
        }

        public FilterEngine Engine { get; private set; }
        public FilterQuery Q { get; private set; }
        public int[] Order { get; private set; }
        public int Count { get; private set; }
        public List<FilterLabel> Labels { get; private set; }
        public bool Open { get; private set; }
        public bool Line { get; private set; }
        public bool Typing { get; private set; }
        public FilterZone Zone { get; private set; }
        public FilterZone Side { get; private set; }
        public int Group { get; private set; }
        public int P { get; private set; }
        public string Text { get; private set; }
        public string Sound { get; private set; }
        public int ScrollRows { get; private set; }
        public string CountText { get; private set; }
        public bool StartInstalled;

        public bool HasPresses { get { return Line || (Open && Zone != FilterZone.Games); } }

        public int FullRows
        {
            get { return fullRows; }
            set { if (fullRows == value || value < 4) return; fullRows = value; if (Engine != null) Show(); }
        }

        public FilterDid Press(FilterKey k, bool again)
        {
            if (!Begin() || Typing) return FilterDid.Nothing;
            Take(k, again);
            return End();
        }

        public FilterDid Tap(FilterTapKind what, int index, bool held)
        {
            if (!Begin()) return FilterDid.Nothing;
            switch (what)
            {
                case FilterTapKind.Group:
                    if (index < 0 || index >= GroupCount || Dead(index)) break;
                    Line = false;
                    EndFind();
                    Group = index;
                    Go(FilterZone.Groups);
                    Fresh();
                    Sound = "move";
                    Show();
                    break;
                case FilterTapKind.Row: TapRow(index, held); break;
                case FilterTapKind.Label: if (index >= 0 && index < Labels.Count) TakeOff(index, true); break;
                case FilterTapKind.ClearAll: ClearAll(); break;
                case FilterTapKind.Count: Toggle(); break;
                case FilterTapKind.More:
                    if (index < 0 || index >= Labels.Count) break;
                    Line = true;
                    P = index + 1;
                    Sound = "move";
                    Show();
                    break;
                case FilterTapKind.Hint: if (index >= 0 && index < HintKeys.Length && !Typing) Take(HintKeys[index], false); break;
                case FilterTapKind.Field: if (Text != null && !Typing) Find(Text); break;
                case FilterTapKind.Cover: ToCovers(); Sound = "move"; Show(); break;
            }
            return End();
        }

        public FilterDid Typed(string text)
        {
            if (!Begin() || !Typing) return FilterDid.Nothing;
            Text = text ?? "";
            at.Remove(Key);
            tops[Key] = 0;
            Fresh();
            Show();
            return End();
        }

        public FilterDid SearchClosed()
        {
            if (!Begin() || !Typing) return FilterDid.Nothing;
            Typing = wasTyping = false;
            if (!AnyUsable()) EndFind();
            Show();
            return End();
        }

        public FilterDid ScrollTo(int top)
        {
            if (!Begin()) return FilterDid.Nothing;
            top = Math.Max(0, Math.Min(top, RowCount - Room));
            if (top != Top) { tops[Key] = top; did |= FilterDid.Look; }
            return End();
        }

        public FilterDid OpenAt(bool line)
        {
            if (!Begin()) return FilterDid.Nothing;
            if (line) GoLine(); else if (!Open) { Side = FilterZone.Values; Toggle(); }
            return End();
        }

        public FilterDid Close()
        {
            if (!Begin()) return FilterDid.Nothing;
            if (Open) Toggle();
            Line = false;
            Show();
            return End();
        }

        public void InGames()
        {
            if (!Begin()) return;
            ToCovers();
            Show();
        }

        public FilterDid Set(FilterQuery q, bool top)
        {
            if (!Begin()) return FilterDid.Nothing;
            Apply(q, top);
            Moved();
            return End();
        }

        public FilterDid Installed(bool on)
        {
            StartInstalled = on;
            if (!Begin()) return FilterDid.Nothing;
            int v = Engine.Find("installed:Installed");
            if (v < 0 || Q.State(v) > 0 == on) return FilterDid.Nothing;
            Apply(Engine.Change(Q, v, on ? 1 : 0), false);
            Moved();
            return End();
        }

        public FilterDid Swap(FilterEngine next)
        {
            if (next == null) return FilterDid.Nothing;
            bool first = !Begin();
            string group = first ? "genre" : GroupId(Group), from = first ? "genre" : GroupId(fromGroup);
            var label = Line && P > 0 && P <= Labels.Count ? Labels[P - 1].Values.Select(v => Engine.Values[v].Id).ToList() : new List<string>();
            var before = new Guid[Count];
            for (int i = 0; i < Count; i++) before[i] = Engine.Games[Order[i]].Id;
            var values = new List<int>();
            var outs = new List<bool>();
            for (int i = 0; i < Q.Count; i++)
            {
                int v = next.Find(Engine.Values[Q.Values[i]].Id);
                if (v >= 0) { values.Add(v); outs.Add(Q.Outs[i]); }
            }
            if (first && StartInstalled && next.Find("installed:Installed") >= 0) { values.Add(next.Find("installed:Installed")); outs.Add(false); }
            if (!first) next.ShuffleAs(Engine);
            Engine = next;
            Order = new int[next.Games.Length];
            Words();
            Group = GroupAt(group);
            fromGroup = GroupAt(from);
            foundText = null;
            Apply(new FilterQuery(values.ToArray(), outs.ToArray(), first ? StartSort : Q.Sort, !first && Q.Up), false);
            int on = Labels.FindIndex(l => l.Values.Any(v => label.Contains(Engine.Values[v].Id)));
            if (on >= 0) P = on + 1;
            Moved();
            bool same = !first && Count == before.Length;
            for (int i = 0; i < Count && same; i++) same = Engine.Games[Order[i]].Id == before[i];
            if (same) did &= ~FilterDid.Filter;
            return End();
        }

        public int GroupCount { get { return Engine == null ? 0 : Engine.Groups.Length + 1; } }
        public int RowCount { get { return Engine == null ? 0 : Sorting ? SortIds.Length : list.Count; } }
        public int GroupSpot { get { return Open && !Line && !Typing && Zone == FilterZone.Groups ? Group : -1; } }
        public int Spot { get { return Open && !Line && !Typing && Zone == FilterZone.Values ? Here() : -1; } }
        public int Top { get { int top; return Engine != null && tops.TryGetValue(Key, out top) ? Math.Max(0, Math.Min(top, RowCount - Room)) : 0; } }
        public string SortText { get { return Open || Q.Sort == FilterSort.Relevance ? null : string.Format(sortedBy, sortNames[(int)Q.Sort]); } }

        public FilterRow GroupRow(int i)
        {
            var row = new FilterRow { Name = i == 0 ? sortBy : Engine.Groups[i - 1].Label, Count = "", Lit = Text == null && i == Group, Dim = Dead(i) };
            if (i == 0) { row.Count = sortNames[(int)Q.Sort]; return row; }
            int n = 0;
            foreach (int v in Q.Values) if (Engine.Values[v].Group.Index == i - 1) n++;
            if (n > 0) row.Count = Number(n, false);
            return row;
        }

        public FilterRow RowAt(int i)
        {
            if (Sorting)
            {
                bool chosen = (int)Q.Sort == i;
                return new FilterRow { Name = sortNames[i], Count = chosen && sortWays[i] != null ? sortWays[i][Q.Up ? 1 : 0] : "", State = (byte)(chosen ? 1 : 0), Dot = true, Small = sortNames[i].Length > 24 };
            }
            var v = list[i];
            int state = Q.State(v.Index), n = Engine.Numbers[v.Index];
            string name = Text == null ? v.Label : v.Long;
            return new FilterRow
            {
                Name = name,
                Count = state < 0 || n == 0 ? "" : Number(n, state == 0 && Engine.Adds[v.Index]),
                State = (byte)(state < 0 ? 2 : state),
                Box = !v.Group.One,
                Dot = v.Group.One,
                Under = v.Under >= 0 && Text == null,
                Dim = state == 0 && n == 0,
                Small = name.Length > 24
            };
        }

        public string[] Hints()
        {
            string one = Q.Count > 0 ? removeFilter : null;
            if (Engine == null) return Hints(null, null, null, null, null, null);
            if (Typing) return Hints(null, type, done, space, delete, null);
            if (Line) return Hints(filter, P > 0 ? remove : clearAll, Count > 0 || Open ? back : null, Open ? searchTags : null, null, null);
            if (!Open) return Hints(filter, null, null, null, null, one);
            string end = Text == null ? close : back;
            if (Zone == FilterZone.Games) return Hints(filter, null, end, searchTags, null, one);
            if (Zone == FilterZone.Groups) return Hints(category, Dead(Group) ? null : open, close, searchTags, null, one);
            int i = Here();
            if (Sorting) return Hints(category, i != (int)Q.Sort ? select : Q.Sort == FilterSort.Random ? shuffleAgain : sortWays[i] != null ? sortWays[i][Q.Up ? 0 : 1] : null, close, searchTags, null, one);
            var v = i < 0 ? null : list[i];
            int state = v == null ? 0 : Q.State(v.Index);
            return Hints(Text == null ? category : null, v == null ? null : state > 0 ? deselect : Can(v, 1) ? select : null, end, searchTags,
                         v == null ? null : state < 0 ? dontExclude : Can(v, -1) ? exclude : null, one);
        }

        private static string[] Hints(string bumpers, string a, string b, string y, string x, string view) { return new[] { bumpers == null ? null : "", bumpers, a, b, y, x, view }; }

        private bool Begin()
        {
            did = FilterDid.Nothing;
            Sound = null;
            ScrollRows = 0;
            had = HasPresses;
            wasOpen = Open;
            wasTyping = Typing;
            return Engine != null;
        }

        private FilterDid End()
        {
            if (HasPresses && !had) did |= FilterDid.Opened;
            if (wasOpen && !Open) did |= FilterDid.Closed;
            else if (had && !HasPresses && (did & FilterDid.ToTopBar) == 0) did |= FilterDid.ToGames;
            if (Typing && !wasTyping) did |= FilterDid.Search;
            if (wasTyping && !Typing) did |= FilterDid.SearchEnd;
            return did;
        }

        private void Take(FilterKey k, bool again)
        {
            if (k == FilterKey.StickUp || k == FilterKey.StickDown)
            {
                if (Count > 0 && (Open || Line)) { ScrollRows = k == FilterKey.StickUp ? -1 : 1; did |= FilterDid.Scroll; }
                return;
            }
            bool arrow = k <= FilterKey.Right;
            if (k == FilterKey.LB || k == FilterKey.RB)
            {
                int d = k == FilterKey.RB ? 1 : -1;
                if (again) { if (runs) NextGroup(d, true); return; }
                runs = Open && !Line && Zone != FilterZone.Games && Text == null;
                if (runs) { NextGroup(d, false); return; }
                if (!Open) { Side = FilterZone.Values; Toggle(); return; }
                if (!Line && Zone != FilterZone.Games) EndFind();
                Line = false;
                Go(FilterZone.Values);
                Sound = "move";
                Show();
                return;
            }
            if (Line) { TakeOnLine(k, again, arrow); return; }
            if (!Open) { if (!again && (k == FilterKey.Up || k == FilterKey.View)) GoLine(); return; }
            if (again && !arrow && k != FilterKey.LT && k != FilterKey.RT) return;
            if (k == FilterKey.View) { GoLine(); return; }
            if (k == FilterKey.Y) { Find(""); return; }
            if (k == FilterKey.B)
            {
                if (Text == null) { Toggle(); return; }
                EndFind();
                Sound = "back";
                Show();
                return;
            }
            if (Zone == FilterZone.Games)
            {
                if (again) return;
                if (k == FilterKey.Up) GoLine();
                else if (k == FilterKey.Left) { Go(Side); Sound = "move"; Show(); }
                return;
            }
            if (k == FilterKey.Up || k == FilterKey.Down) { Step(k == FilterKey.Down ? 1 : -1, again); return; }
            if (k == FilterKey.LT || k == FilterKey.RT) { Page(k == FilterKey.RT ? 1 : -1); return; }
            if (again) return;
            if (k == FilterKey.Left)
            {
                if (Zone != FilterZone.Values) return;
                Sound = Text != null ? "back" : "move";
                EndFind();
                Go(FilterZone.Groups);
                Show();
                return;
            }
            if (k == FilterKey.Right)
            {
                if (Zone == FilterZone.Groups && !Dead(Group)) Go(FilterZone.Values);
                else if (Count > 0) Go(FilterZone.Games);
                else { GoLine(); return; }
                Sound = "move";
                Show();
                return;
            }
            if (Unseen()) { Look(); return; }
            if (k == FilterKey.A) Act();
            else if (k == FilterKey.X) LeaveOut();
        }

        private void TakeOnLine(FilterKey k, bool again, bool arrow)
        {
            int n = Labels.Count;
            if (again && !arrow) return;
            if (k == FilterKey.Left || k == FilterKey.Right)
            {
                int to = P + (k == FilterKey.Right ? 1 : -1);
                if (again && (to < 0 || to > n)) return;
                P = (to + n + 1) % (n + 1);
                Sound = "move";
            }
            else if (k == FilterKey.A) { if (P > 0) TakeOff(P - 1, false); else ClearAll(); return; }
            else if (k == FilterKey.Down || k == FilterKey.B || k == FilterKey.View)
            {
                if (!Open && Count == 0) return;
                Line = false;
                if (Open && Zone == FilterZone.Games && Count == 0) Go(Side);
                Sound = k == FilterKey.Down ? "move" : "back";
            }
            else if (k == FilterKey.Y && Open) { Find(""); return; }
            else if (k == FilterKey.Up && !again && !Open && Count > 0)
            {
                Line = false;
                did |= FilterDid.ToTopBar;
                Sound = "move";
            }
            else return;
            Show();
        }

        private void Toggle()
        {
            Open = !Open;
            if (Open)
            {
                Line = false;
                Go(Side);
                if (Zone == FilterZone.Values && Dead(Group)) Go(FilterZone.Groups);
                Fresh();
            }
            else
            {
                EndFind();
                Line = false;
                Zone = FilterZone.Games;
                if (Count == 0 && Labels.Count > 0) { Line = true; P = Labels.Count; }
            }
            Sound = Open ? "select" : "back";
            Show();
        }

        private void NextGroup(int d, bool again)
        {
            int i = Group;
            for (int k = 0; k < GroupCount; k++)
            {
                i += d;
                if (i < 0 || i >= GroupCount) { if (again) return; i = (i + GroupCount) % GroupCount; }
                if (!Dead(i)) break;
            }
            kept = null;
            Group = i;
            Go(FilterZone.Values);
            Fresh();
            Sound = "move";
            Show();
        }

        private void Step(int d, bool again)
        {
            if (Zone == FilterZone.Groups)
            {
                int g = Group;
                do g += d; while (g >= 0 && g < GroupCount && Dead(g));
                if (g < 0 || g >= GroupCount)
                {
                    if (again || (d < 0 && TopLine())) return;
                    g = d > 0 ? 0 : GroupCount - 1;
                    while (Dead(g)) g += d;
                }
                if (g != Group) Sound = "move";
                Group = g;
                Fresh();
                Show();
                return;
            }
            int s = Here(), i = s + d;
            if (s < 0) return;
            if (Unseen()) { Look(); return; }
            while (i >= 0 && i < RowCount && !Usable(i)) i += d;
            if (i < 0 || i >= RowCount)
            {
                if (again || (d < 0 && TopLine())) return;
                i = d > 0 ? FirstUsable() : LastUsable();
            }
            MoveTo(i, s);
        }

        private void Page(int d)
        {
            if (Zone != FilterZone.Values || RowCount == 0) return;
            int s = Here(), i;
            if (Text == null && GroupId(Group) == "year")
            {
                i = s + d;
                while (i >= 0 && i < RowCount && (list[i].Under >= 0 || !Usable(i))) i += d;
                MoveTo(i, s);
                return;
            }
            i = Math.Max(0, Math.Min(RowCount - 1, s + d * (Room - 1)));
            while (i >= 0 && i < RowCount && !Usable(i)) i += d;
            if (i < 0 || i >= RowCount)
            {
                i = d > 0 ? LastUsable() : FirstUsable();
                if ((i - s) * d < 0) i = s;
            }
            MoveTo(i, s);
        }

        private void MoveTo(int i, int from)
        {
            if (i != from && i >= 0 && i < RowCount) Sound = "move";
            SetSpot(i);
            Show();
        }

        private void Act()
        {
            if (Zone == FilterZone.Groups)
            {
                if (Dead(Group)) Sound = "back"; else { Go(FilterZone.Values); Sound = "move"; }
                Show();
                return;
            }
            int i = Here();
            if (i < 0) return;
            Sound = "back";
            if (Sorting)
            {
                bool same = i == (int)Q.Sort;
                if (same && sortWays[i] == null && Q.Sort != FilterSort.Random) { Show(); return; }
                if (i == (int)FilterSort.Random) Engine.Shuffle(new Random());
                SetSpot(i);
                Apply(Q.Sorted((FilterSort)i, same && sortWays[i] != null && !Q.Up), true);
                Sound = "select";
                Show();
                return;
            }
            Mark(list[i], Q.State(list[i].Index) > 0 ? 0 : 1, i);
        }

        private void LeaveOut()
        {
            int i = Zone == FilterZone.Values && !Sorting ? Here() : -1;
            if (i < 0) return;
            Sound = "back";
            Mark(list[i], Q.State(list[i].Index) < 0 ? 0 : -1, i);
        }

        // No Fresh() here: a row that has gone grey stays in its place until the list is opened again.
        private void Mark(FilterValue v, int way, int row)
        {
            if (way == 0 || Can(v, way))
            {
                SetSpot(row);
                kept = v.Id;
                Apply(Engine.Change(Q, v.Index, way), true);
                Sound = "select";
            }
            Show();
        }

        private void TapRow(int i, bool held)
        {
            if (i < 0 || i >= RowCount || !Usable(i)) return;
            Typing = false;
            Line = false;
            Go(FilterZone.Values);
            SetSpot(i);
            still = true;
            if (!Sorting && (Q.State(list[i].Index) < 0 || (held && Engine.Excludable(Q, list[i])))) LeaveOut(); else Act();
            still = false;
        }

        private void ToCovers()
        {
            Typing = false;
            if (Text != null && !AnyUsable()) EndFind();
            Line = false;
            if (Open && Count > 0) Go(FilterZone.Games);
        }

        private bool GoLine()
        {
            if (Labels.Count == 0) return false;
            Line = true;
            P = Labels.Count;
            Sound = "move";
            Show();
            return true;
        }

        private bool TopLine()
        {
            if (Q.Count == 0) return false;
            Line = true;
            P = 0;
            Sound = "move";
            Show();
            return true;
        }

        private void LeaveLine()
        {
            Line = false;
            if (Open && Zone != FilterZone.Games) { EndFind(); Go(FilterZone.Groups); }
        }

        private void TakeOff(int label, bool tapped)
        {
            var q = Q;
            foreach (int v in Labels[label].Values) q = Engine.Change(q, v, 0);
            Apply(q, Open && Zone != FilterZone.Games);
            if (Count == 0 && !Open && Labels.Count > 0) { Line = true; P = Labels.Count; }
            if (tapped && Line && label + 1 < P) P--;
            P = Math.Max(1, Math.Min(P, Labels.Count));
            if (Labels.Count == 0 && Line) LeaveLine();
            if (Count == 0 && Labels.Count > 0 && !Line) { Typing = false; Line = true; P = Labels.Count; }
            Fresh();
            Sound = "select";
            Show();
        }

        private void ClearAll()
        {
            Line = false;
            Apply(Q.Cleared(), true);
            Place sort;
            bool sorted = at.TryGetValue(SortKey, out sort);
            at.Clear();
            if (sorted) at[SortKey] = sort;
            tops.Clear();
            if (Open) { EndFind(); Group = GroupAt("genre"); Go(FilterZone.Groups); }
            Fresh();
            Sound = "select";
            Show();
        }

        private void Find(string again)
        {
            if (Text == null) { fromGroup = Group; fromZone = Zone == FilterZone.Games ? Side : Zone; }
            Line = false;
            Text = again;
            foundText = null;
            at.Remove(Key);
            tops[Key] = 0;
            Go(FilterZone.Values);
            Fresh();
            Typing = true;
            Sound = "select";
            Show();
        }

        private void EndFind()
        {
            if (Text == null) return;
            Text = null;
            Typing = false;
            Group = fromGroup;
            Go(fromZone);
            if (Zone == FilterZone.Values && Dead(Group)) Go(FilterZone.Groups);
            Fresh();
        }

        private bool Unseen()
        {
            int s = Here();
            return Zone == FilterZone.Values && (s < Top || s >= Top + Room);
        }

        private void Look()
        {
            int i = Top;
            while (i < RowCount && !Usable(i)) i++;
            MoveTo(i, -1);
        }

        private const string SortKey = "sort", FindKey = "find";
        private bool Sorting { get { return Group == 0 && Text == null; } }
        private string Key { get { return Text == null ? GroupId(Group) : FindKey; } }
        private int Room { get { return fullRows - (Text == null ? 0 : 1); } }

        private string GroupId(int group) { return group == 0 ? SortKey : Engine.Groups[group - 1].Id; }

        private int GroupAt(string id)
        {
            if (id != SortKey) for (int i = 0; i < Engine.Groups.Length; i++) if (Engine.Groups[i].Id == id) return i + 1;
            return id == SortKey ? 0 : Math.Min(1, Engine.Groups.Length);
        }

        private string IdAt(int i) { return Sorting ? SortIds[i] : list[i].Id; }
        private bool Dead(int group) { return group != 0 && Engine.Dead(Q, Engine.Groups[group - 1]); }
        private bool Usable(int i) { return Sorting || Engine.Numbers[list[i].Index] != 0 || Q.State(list[i].Index) != 0; }
        private bool AnyUsable() { return FirstUsable() >= 0; }
        private int FirstUsable() { for (int i = 0; i < RowCount; i++) if (Usable(i)) return i; return -1; }
        private int LastUsable() { for (int i = RowCount - 1; i >= 0; i--) if (Usable(i)) return i; return -1; }
        private bool Can(FilterValue v, int way) { return (way > 0 || Engine.Excludable(Q, v)) && Engine.Leaves(Engine.Change(Q, v.Index, way)); }

        private void Go(FilterZone zone)
        {
            if (zone != FilterZone.Values) kept = null;
            Zone = zone;
            if (zone != FilterZone.Games) Side = zone;
        }

        private int Here()
        {
            int n = RowCount, i = -1;
            if (n == 0) return -1;
            Place was;
            if (at.TryGetValue(Key, out was)) for (int k = 0; k < n && i < 0; k++) if (IdAt(k) == was.Id) i = k;
            if (i < 0) i = Math.Min(was.Row, n - 1);
            if (kept != null && IdAt(i) == kept) return i;
            for (int k = i; k < n; k++) if (Usable(k)) return k;
            for (int k = i; k >= 0; k--) if (Usable(k)) return k;
            return -1;
        }

        private void SetSpot(int i)
        {
            if (i < 0 || i >= RowCount) return;
            string id = IdAt(i);
            if (id != kept) kept = null;
            at[Key] = new Place { Id = id, Row = i };
        }

        private void Fresh()
        {
            if (Text != null)
            {
                if (foundText != Text)
                {
                    var all = Engine.Search(Text);
                    found = new List<FilterValue>(all.Count);
                    foreach (var v in all) if (Engine.Numbers[v.Index] != 0 || Q.State(v.Index) != 0) found.Add(v);
                    foreach (var v in all) if (Engine.Numbers[v.Index] == 0 && Q.State(v.Index) == 0) found.Add(v);
                    foundText = Text;
                }
                list = found;
                return;
            }
            list = shown;
            if (Group == 0) return;
            var g = Engine.Groups[Group - 1];
            Engine.Shown(Q, g, shown);
            if (shown.Count == 0) foreach (var v in g.Values) if (!v.Hidden) shown.Add(v);
        }

        private void Apply(FilterQuery q, bool top)
        {
            Q = q;
            Engine.Count(q);
            Count = Engine.Matches(q, Order);
            Labels = Engine.Labels(q);
            CountText = Count == 1 ? oneGame : string.Format(manyGames, Count);
            did |= FilterDid.Filter;
            if (top) did |= FilterDid.Top;
        }

        private void Moved()
        {
            if (Line && Labels.Count == 0) LeaveLine();
            if (Line) P = Math.Min(P, Labels.Count);
            if (Open && Zone == FilterZone.Games && Count == 0) Go(Side);
            Fresh();
            still = true;
            Show();
            still = false;
        }

        private void Show()
        {
            did |= FilterDid.Look;
            if (!Open) return;
            if (Zone == FilterZone.Values && Text == null && Here() < 0) Go(FilterZone.Groups);
            int top = Top, s = Spot, spare = still ? 0 : 1;
            if (s >= 0 && s < top + spare) top = Math.Max(0, s - spare);
            else if (s >= top + Room - spare) top = Math.Min(Math.Max(0, RowCount - Room), s - Room + 2 + spare);
            tops[Key] = top;
        }

        private string Say(string key, string english) { return say("LOC_KX_Flt" + key, english); }

        private string Number(int n, bool plus)
        {
            if (n >= numbers.Length) { Array.Resize(ref numbers, Math.Max(n, Engine.Games.Length) + 1); Array.Resize(ref pluses, numbers.Length); }
            var words = plus ? pluses : numbers;
            return words[n] ?? (words[n] = (plus ? "+" : "") + n.ToString(CultureInfo.InvariantCulture));
        }

        private void Words()
        {
            string newest = Say("Newest", "Newest first"), oldest = Say("Oldest", "Oldest first"), highest = Say("Highest", "Highest first"), lowest = Say("Lowest", "Lowest first");
            sortNames = new[]
            {
                Say("SortRelevance", "Relevance"), Say("SortRandom", "Random"), Say("SortLastPlayed", "Last played"), Say("SortHours", "Hours played"), Say("SortAdded", "Date added"),
                Say("SortReleased", "Release date"), Say("SortUser", "User rating"), Say("SortCritic", "Critic rating"), Say("SortSize", "Install size"), Say("SortName", "Name")
            };
            sortWays = new[]
            {
                null, null, new[] { Say("MostRecent", "Most recent"), Say("LongestAgo", "Longest ago") }, new[] { Say("MostPlayed", "Most played"), Say("LeastPlayed", "Least played") }, new[] { newest, oldest },
                new[] { newest, oldest }, new[] { highest, lowest }, new[] { highest, lowest }, new[] { Say("Largest", "Largest first"), Say("Smallest", "Smallest first") }, new[] { Say("AToZ", "A to Z"), Say("ZToA", "Z to A") }
            };
            sortBy = Say("SortBy", "Sort by");
            sortedBy = Say("SortedBy", "Sort by: {0}");
            oneGame = Say("OneGame", "1 game");
            manyGames = Say("Games", "{0} games");
            filter = Say("Filter", "Filter");
            category = Say("Category", "Category");
            open = Say("Open", "Open");
            select = Say("Select", "Select");
            deselect = Say("Deselect", "Deselect");
            shuffleAgain = Say("ShuffleAgain", "Shuffle again");
            exclude = Say("Exclude", "Exclude");
            dontExclude = Say("DontExclude", "Don't exclude");
            remove = Say("Remove", "Remove");
            clearAll = Say("ClearAll", "Clear all");
            removeFilter = Say("RemoveFilter", "Remove filter");
            searchTags = Say("SearchTags", "Search tags");
            close = say("LOC_KX_Close", "Close");
            back = say("LOC_KX_Back", "Back");
            type = say("LOC_KX_HintType", "Type");
            done = say("LOC_KX_KeyDoneV2", "Done");
            space = say("LOC_KX_KeySpace", "Space");
            delete = say("LOC_KX_HintDelete", "Delete");
        }
    }
}
