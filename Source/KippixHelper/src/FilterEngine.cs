using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace KippixHelper
{
    internal sealed class FilterGame
    {
        public Guid Id;
        public string Name = "", Platform = "", PlatformFull = "";
        public bool Installed, RatedOnSteam;
        public long Seconds, LastPlayed, Added, Size;
        public int Year, User, Critic;
        public List<string> Players = new List<string>();
        public List<KeyValuePair<string, int>> Tags = new List<KeyValuePair<string, int>>();
        public bool Played { get { return Seconds > 0 || LastPlayed > 0; } }
    }

    internal sealed class FilterTagPlace
    {
        public string Group;
        public bool Hidden;
    }

    internal sealed class FilterGroup
    {
        public string Id, Label;
        public bool Either, One, Fixed, Exclude;
        public int Index;
        public FilterValue[] Values;
    }

    internal sealed class FilterValue
    {
        public int Index, Size, Min, Under = -1;
        public string Id, Label, Long, Of;
        public bool Hidden;
        public FilterGroup Group;
        internal uint[] Set;
        internal byte[] Weight;
        internal string[] Starts, OfStarts;
    }

    internal sealed class FilterLabel
    {
        public string Text;
        public int[] Values;
    }

    internal enum FilterSort { Relevance, Random, LastPlayed, Hours, Added, Released, User, Critic, Size, Name }

    internal sealed class FilterQuery
    {
        public static readonly FilterQuery Empty = new FilterQuery(new int[0], new bool[0], FilterSort.Relevance, false);
        public readonly int[] Values;
        public readonly bool[] Outs;
        public readonly FilterSort Sort;
        public readonly bool Up;

        public FilterQuery(int[] values, bool[] outs, FilterSort sort, bool up) { Values = values; Outs = outs; Sort = sort; Up = up; }
        public int Count { get { return Values.Length; } }
        public FilterQuery Sorted(FilterSort sort, bool up) { return new FilterQuery(Values, Outs, sort, up); }
        public FilterQuery Cleared() { return new FilterQuery(Empty.Values, Empty.Outs, Sort, Up); }
        public int State(int value)
        {
            for (int i = 0; i < Values.Length; i++) if (Values[i] == value) return Outs[i] ? -1 : 1;
            return 0;
        }
    }

    // One caller at a time: it keeps its working space. Built on a worker; a changed library gets a new one.
    internal sealed class FilterEngine
    {
        public readonly FilterGame[] Games;
        public readonly FilterGroup[] Groups;
        public readonly FilterValue[] Values;

        private readonly Func<string, string, string> say;
        private readonly Dictionary<string, int> valueById = new Dictionary<string, int>();
        private readonly int words;
        private readonly uint[] every;
        private readonly int[][] orders = new int[20][];
        private readonly int[][] copies;
        private int[] lastPlace, shuffled;

        public int Matching { get; private set; }
        public readonly int[] Numbers;
        public readonly bool[] Adds;

        private readonly uint[] now, from, some;
        private uint[] keys = new uint[0];
        private int[] tryValues = new int[16];
        private bool[] tryOuts = new bool[16];
        private int tryCount;

        public static readonly string[] PlayerNames = { "Single player", "Local multiplayer", "Local co-op", "Split screen", "Online multiplayer", "Online co-op", "PvP", "Cross-platform" };
        private static readonly int[] Ratings = { 95, 90, 85, 80, 75, 70, 65, 60, 55, 50 };
        private static readonly Dictionary<string, string> Also = new Dictionary<string, string>
        {
            { "Relaxing", "calm chill cozy easy" }, { "Horror", "scary" }, { "Family Friendly", "kids children" }, { "Local multiplayer", "couch sofa two players same screen" },
            { "Local co-op", "couch sofa two players same screen" }, { "Split screen", "same screen" }, { "Not played", "unplayed new" }, { "Racing", "cars driving" },
            { "Funny", "humour" }, { "Difficult", "hard" }, { "Short", "quick" }, { "Science Fiction", "scifi" }
        };

        public FilterEngine(IEnumerable<FilterGame> games, IDictionary<string, FilterTagPlace> places, Func<string, string, string> say, IEnumerable<IList<Guid>> copies = null)
        {
            this.say = say ?? ((key, english) => english);
            Games = games.ToArray();
            words = (Games.Length + 31) / 32;
            every = new uint[words]; now = new uint[words]; from = new uint[words]; some = new uint[words];
            for (int i = 0; i < Games.Length; i++) every[i >> 5] |= 1u << (i & 31);

            var at = new Dictionary<Guid, int>();
            for (int i = 0; i < Games.Length; i++) at[Games[i].Id] = i;
            this.copies = (copies ?? new IList<Guid>[0]).Select(c => c.Where(at.ContainsKey).Select(id => at[id]).ToArray()).Where(c => c.Length > 1).ToArray();

            var made = new List<FilterGroup>();
            made.Add(Fact("installed", "LOC_KX_FltInstalled", "Installed", false, true, false, new[]
            {
                Value("Installed", Text("Installed", "Installed"), g => g.Installed), Value("Not installed", Text("NotInstalled", "Not installed"), g => !g.Installed)
            }));
            made.AddRange(TagGroups(places));
            made.Add(Fact("year", "LOC_KX_FltYear", "Release year", true, false, true, Years()));
            made.Add(Fact("rating", "LOC_KX_FltRating", "User rating", false, true, true, RatingRows()));
            made.Add(Fact("played", "LOC_KX_FltPlayed", "Played", false, true, false, new[]
            {
                Value("Played", Text("PlayedRow", "Played"), g => g.Played), Value("Not played", Text("NotPlayed", "Not played"), g => !g.Played)
            }));

            Groups = made.Where(g => g.Values.Length > 0).ToArray();
            Values = Groups.SelectMany(g => g.Values).ToArray();
            for (int i = 0; i < Groups.Length; i++) Groups[i].Index = i;
            for (int i = 0; i < Values.Length; i++) { Values[i].Index = i; valueById[Values[i].Id] = i; }
            foreach (var v in Values) if (v.Group.Id == "year" && v.Under == 0) v.Under = valueById["year:" + v.Label.Substring(0, 3) + "0s"];
            Numbers = new int[Values.Length];
            Adds = new bool[Values.Length];
            foreach (FilterSort s in Enum.GetValues(typeof(FilterSort))) if (s != FilterSort.Relevance && s != FilterSort.Random) { orders[2 * (int)s] = InOrder(s, false); orders[2 * (int)s + 1] = InOrder(s, true); }
            lastPlace = Places(orders[2 * (int)FilterSort.LastPlayed]);
            Shuffle(new Random());
            Count(FilterQuery.Empty);
        }

        public int Find(string id) { int i; return id != null && valueById.TryGetValue(id, out i) ? i : -1; }

        private string Text(string key, string english) { return say("LOC_KX_Flt" + key, english); }

        private FilterValue Value(string id, string label, Func<FilterGame, bool> has, string longText = null, string also = null)
        {
            var v = new FilterValue { Id = id, Label = label, Long = longText ?? label, Set = new uint[words] };
            for (int i = 0; i < Games.Length; i++) if (has(Games[i])) { v.Set[i >> 5] |= 1u << (i & 31); v.Size++; }
            string more; Also.TryGetValue(id, out more);
            v.Starts = StartsOf(v.Long + " " + label + (label != id ? " " + id : "") + " " + more + " " + also);
            return v;
        }

        private FilterGroup Fact(string id, string key, string english, bool either, bool one, bool exclude, FilterValue[] values)
        {
            return Group(new FilterGroup { Id = id, Label = say(key, english), Either = either, One = one, Exclude = exclude, Fixed = true, Values = values }, null);
        }

        private static FilterGroup Group(FilterGroup g, string of)
        {
            var starts = StartsOf(of ?? g.Label);
            foreach (var v in g.Values) { v.Id = g.Id + ":" + v.Id; v.Group = g; v.Of = of ?? g.Label; v.OfStarts = starts; }
            return g;
        }

        private FilterValue[] Years()
        {
            var years = new HashSet<int>(Games.Where(g => g.Year > 0).Select(g => g.Year));
            var rows = new List<FilterValue>();
            if (years.Count == 0) return rows.ToArray();
            int first = years.Min() / 10 * 10;
            for (int d = years.Max() / 10 * 10; d >= first; d -= 10)
            {
                int low = d;
                string name = d.ToString("0000", CultureInfo.InvariantCulture) + "s";
                rows.Add(Value(name, name, g => g.Year >= low && g.Year < low + 10, null, name.Substring(2) + " " + string.Join(" ", Enumerable.Range(low, 10))));
                for (int y = d + 9; y >= d; y--)
                {
                    int year = y;
                    if (!years.Contains(y)) continue;
                    var v = Value(y.ToString("0000", CultureInfo.InvariantCulture), y.ToString("0000", CultureInfo.InvariantCulture), g => g.Year == year);
                    v.Under = 0;
                    rows.Add(v);
                }
            }
            return rows.ToArray();
        }

        private FilterValue[] RatingRows()
        {
            var rows = new List<FilterValue>();
            foreach (int r in Ratings)
            {
                int low = r;
                var v = Value(r + " and up", string.Format(Text("AndUp", "{0} and up"), r), g => g.User >= low, string.Format(Text("RatedAndUp", "Rated {0} and up"), r));
                v.Min = r;
                rows.Add(v);
            }
            rows.Add(Value("Below 50", Text("Below50", "Below 50"), g => g.User > 0 && g.User < 50, Text("RatedBelow50", "Rated below 50")));
            rows.Add(Value("No rating", Text("NoRating", "No rating"), g => g.User <= 0, Text("NoUserRating", "No user rating")));
            return rows.ToArray();
        }

        private IEnumerable<FilterGroup> TagGroups(IDictionary<string, FilterTagPlace> places)
        {
            var groups = new[]
            {
                new FilterGroup { Id = "genre", Label = Text("Genre", "Genre") }, new FilterGroup { Id = "sub", Label = Text("SubGenre", "Sub-genre") }, new FilterGroup { Id = "mood", Label = Text("Moods", "Moods") },
                new FilterGroup { Id = "theme", Label = Text("Themes", "Themes") }, new FilterGroup { Id = "players", Label = Text("Players", "Players"), Fixed = true }, new FilterGroup { Id = "look", Label = Text("Visuals", "Visuals") },
                new FilterGroup { Id = "feature", Label = Text("Features", "Features") }, new FilterGroup { Id = "console", Label = Text("Platform", "Platform"), Either = true }
            };
            var rows = groups.ToDictionary(g => g.Id, g => new Dictionary<string, FilterValue>(StringComparer.Ordinal));
            Action<string, string, int, int, bool, string> put = (group, name, game, weight, hidden, also) =>
            {
                FilterValue v;
                if (!rows[group].TryGetValue(name, out v))
                {
                    v = Value(name, name, g => false, null, also);
                    v.Hidden = hidden;
                    rows[group][name] = v;
                }
                uint bit = 1u << (game & 31);
                if ((v.Set[game >> 5] & bit) == 0) { v.Set[game >> 5] |= bit; v.Size++; }
                if (weight <= 0) return;
                if (v.Weight == null) v.Weight = new byte[Games.Length];
                v.Weight[game] = (byte)Math.Min(255, Math.Max(weight, (int)v.Weight[game]));
            };
            for (int i = 0; i < Games.Length; i++)
            {
                foreach (var t in Games[i].Tags)
                {
                    FilterTagPlace p;
                    if (!places.TryGetValue(t.Key, out p) || !rows.ContainsKey(p.Group)) p = new FilterTagPlace { Group = "feature" };
                    put(p.Group, t.Key, i, p.Group == "players" ? 0 : t.Value, p.Hidden, null);
                }
                foreach (string p in Games[i].Players) put("players", p, i, 0, false, null);
                if (Games[i].Platform.Length > 0) put("console", Games[i].Platform, i, 0, false, Games[i].PlatformFull);
            }
            foreach (var g in groups)
            {
                g.Exclude = true;
                g.Values = (g.Id == "players" ? rows[g.Id].Values.OrderBy(v => { int at = Array.IndexOf(PlayerNames, v.Id); return at < 0 ? 99 : at; })
                                              : rows[g.Id].Values.OrderByDescending(v => v.Size).ThenBy(v => v.Label, Words)).ToArray();
                yield return Group(g, g.Id == "console" ? g.Label + " console" : null);
            }
        }

        private sealed class WordOrder : IComparer<string>
        {
            public int Compare(string a, string b) { return CultureInfo.InvariantCulture.CompareInfo.Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.StringSort); }
        }
        private static readonly WordOrder Words = new WordOrder();

        private static string SortName(string name)
        {
            foreach (string start in new[] { "the ", "a " }) if (name.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return name.Substring(start.Length);
            return name;
        }

        private static long Amount(FilterGame g, FilterSort s)
        {
            switch (s)
            {
                case FilterSort.LastPlayed: return g.LastPlayed;
                case FilterSort.Hours: return g.Seconds;
                case FilterSort.Added: return g.Added;
                case FilterSort.Released: return g.Year;
                case FilterSort.User: return g.User;
                case FilterSort.Critic: return g.Critic;
                default: return g.Size;
            }
        }

        private int[] InOrder(FilterSort s, bool up)
        {
            var names = CultureInfo.GetCultureInfo("en-US").CompareInfo;
            var byName = Enumerable.Range(0, Games.Length).OrderBy(i => s == FilterSort.Name ? SortName(Games[i].Name) : Games[i].Name, Comparer<string>.Create((a, b) => names.Compare(a, b))).ThenBy(i => Games[i].Id).ToArray();
            if (s == FilterSort.Name) { if (up) Array.Reverse(byName); return byName; }
            var with = byName.Where(i => Amount(Games[i], s) > 0);
            return (up ? with.OrderBy(i => Amount(Games[i], s)) : with.OrderByDescending(i => Amount(Games[i], s))).Concat(byName.Where(i => Amount(Games[i], s) <= 0)).ToArray();
        }

        private static int[] Places(int[] order)
        {
            var place = new int[order.Length];
            for (int i = 0; i < order.Length; i++) place[order[i]] = i;
            return place;
        }

        public void Shuffle(Random random)
        {
            var order = Enumerable.Range(0, Games.Length).ToArray();
            for (int i = order.Length - 1; i > 0; i--) { int j = random.Next(i + 1), x = order[i]; order[i] = order[j]; order[j] = x; }
            shuffled = order;
        }

        public void ShuffleAs(FilterEngine before)
        {
            var at = new Dictionary<Guid, int>();
            for (int i = 0; i < before.shuffled.Length; i++) at[before.Games[before.shuffled[i]].Id] = i;
            shuffled = Enumerable.Range(0, Games.Length).OrderBy(i => { int k; return at.TryGetValue(Games[i].Id, out k) ? k : int.MaxValue; }).ToArray();
        }

        public int Matches(FilterQuery q, int[] into)
        {
            Test(q.Values, q.Outs, q.Count, -1, false, from);
            OneOfEach(from);
            int n = 0;
            if (q.Sort != FilterSort.Relevance)
            {
                foreach (int i in q.Sort == FilterSort.Random ? shuffled : orders[2 * (int)q.Sort + (q.Up ? 1 : 0)]) if ((from[i >> 5] & 1u << (i & 31)) != 0) into[n++] = i;
                return n;
            }
            var last = orders[2 * (int)FilterSort.LastPlayed];
            if (keys.Length < Games.Length) keys = new uint[Games.Length];
            for (int i = 0; i < Games.Length; i++)
            {
                if ((from[i >> 5] & 1u << (i & 31)) == 0) continue;
                uint strength = 0;
                for (int k = 0; k < q.Values.Length; k++) if (!q.Outs[k]) { var w = Values[q.Values[k]].Weight; if (w != null) strength += w[i]; }
                keys[n++] = (0xFFFF - Math.Min(0xFFFF, strength)) << 16 | (uint)lastPlace[i];
            }
            Array.Sort(keys, 0, n);
            for (int k = 0; k < n; k++) into[k] = last[keys[k] & 0xFFFF];
            return n;
        }

        private static int Bits(uint x)
        {
            x -= x >> 1 & 0x55555555;
            x = (x & 0x33333333) + (x >> 2 & 0x33333333);
            return (int)((x + (x >> 4) & 0x0F0F0F0F) * 0x01010101 >> 24);
        }

        private int Size(uint[] a) { return Both(a, every); }

        private int Both(uint[] a, uint[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++) n += Bits(a[i] & b[i]);
            foreach (var c in copies)
            {
                int here = 0;
                foreach (int g in c) if ((a[g >> 5] & b[g >> 5] & 1u << (g & 31)) != 0) here++;
                if (here > 1) n -= here - 1;
            }
            return n;
        }

        private void OneOfEach(uint[] a)
        {
            foreach (var c in copies)
            {
                bool shown = false;
                foreach (int g in c)
                {
                    if ((a[g >> 5] & 1u << (g & 31)) == 0) continue;
                    if (shown) a[g >> 5] &= ~(1u << (g & 31));
                    shown = true;
                }
            }
        }

        private static bool Meet(uint[] a, uint[] b) { for (int i = 0; i < a.Length; i++) if ((a[i] & b[i]) != 0) return true; return false; }

        private void Test(int[] values, bool[] outs, int count, int without, bool ticks, uint[] into)
        {
            Array.Copy(every, into, words);
            for (int k = 0; k < count; k++)
            {
                var v = Values[values[k]];
                bool here = v.Group.Index == without;
                if (outs[k]) { if (here && !ticks) continue; for (int i = 0; i < words; i++) into[i] &= ~v.Set[i]; continue; }
                if (here) continue;
                if (!v.Group.Either) { for (int i = 0; i < words; i++) into[i] &= v.Set[i]; continue; }
                bool first = true;
                for (int j = 0; j < k && first; j++) if (!outs[j] && Values[values[j]].Group == v.Group) first = false;
                if (!first) continue;
                Array.Copy(v.Set, some, words);
                for (int j = k + 1; j < count; j++) if (!outs[j] && Values[values[j]].Group == v.Group) { var set = Values[values[j]].Set; for (int i = 0; i < words; i++) some[i] |= set[i]; }
                for (int i = 0; i < words; i++) into[i] &= some[i];
            }
        }

        public void Count(FilterQuery q)
        {
            Test(q.Values, q.Outs, q.Count, -1, false, now);
            Matching = Size(now);
            foreach (var g in Groups)
            {
                var pool = now;
                if (g.Either) { Test(q.Values, q.Outs, q.Count, g.Index, true, from); pool = from; }
                bool plain = !g.One && !g.Either;
                foreach (var v in g.Values) { Adds[v.Index] = false; if (plain || (!g.One && q.State(v.Index) > 0)) Numbers[v.Index] = Both(pool, v.Set); else Numbers[v.Index] = -1; }
            }
            foreach (var v in Values)
            {
                if (Numbers[v.Index] >= 0) continue;
                Try(q, v.Index, 1);
                bool adds = AddsTo(q, v);
                Test(tryValues, tryOuts, tryCount, -1, false, from);
                Adds[v.Index] = adds;
                Numbers[v.Index] = Size(from) - (adds ? Matching : 0);
            }
        }

        private bool AddsTo(FilterQuery q, FilterValue v)
        {
            if (!v.Group.Either || q.State(v.Index) > 0) return false;
            bool any = false;
            for (int i = 0; i < q.Values.Length; i++)
            {
                if (q.Outs[i]) continue;
                bool stays = false;
                for (int k = 0; k < tryCount && !stays; k++) stays = tryValues[k] == q.Values[i] && !tryOuts[k];
                if (!stays) return false;
                if (Values[q.Values[i]].Group == v.Group) any = true;
            }
            return any;
        }

        public bool Leaves(FilterQuery q)
        {
            Test(q.Values, q.Outs, q.Count, -1, false, from);
            for (int i = 0; i < words; i++) if (from[i] != 0) return true;
            return false;
        }

        private static bool Range(FilterValue on, FilterValue no) { return on.Min > 0 && no.Min > on.Min; }

        public bool Excludable(FilterQuery q, FilterValue v)
        {
            if (!v.Group.Exclude) return false;
            if (!v.Group.One) return true;
            for (int i = 0; i < q.Values.Length; i++)
            {
                var o = Values[q.Values[i]];
                if (!q.Outs[i] && o.Group == v.Group) return o == v || Range(o, v);
            }
            return true;
        }

        public FilterQuery Change(FilterQuery q, int value, int way)
        {
            Try(q, value, way);
            var values = new int[tryCount]; var outs = new bool[tryCount];
            Array.Copy(tryValues, values, tryCount); Array.Copy(tryOuts, outs, tryCount);
            return new FilterQuery(values, outs, q.Sort, q.Up);
        }

        private void Try(FilterQuery q, int value, int way)
        {
            if (tryValues.Length < q.Values.Length + 1) { tryValues = new int[q.Values.Length * 2 + 8]; tryOuts = new bool[q.Values.Length * 2 + 8]; }
            var v = Values[value];
            bool had = false;
            tryCount = 0;
            for (int i = 0; i < q.Values.Length; i++)
            {
                int x = q.Values[i]; bool isOut = q.Outs[i]; var o = Values[x];
                if (x == value) { if (way == 0) continue; had = true; tryValues[tryCount] = x; tryOuts[tryCount++] = way < 0; continue; }
                if (way != 0)
                {
                    // A year and its decade take each other's place; only "2010s without 2015" keeps both.
                    if (v.Under == x && !(way < 0 && !isOut)) continue;
                    if (o.Under == value && !(way > 0 && isOut)) continue;
                    if (v.Group.One && o.Group == v.Group)
                    {
                        bool same = isOut == (way < 0);
                        if (same ? way > 0 || (v.Min > 0 && o.Min > 0) : way > 0 && !Range(v, o)) continue;
                    }
                }
                tryValues[tryCount] = x; tryOuts[tryCount++] = isOut;
            }
            if (way != 0 && !had) { tryValues[tryCount] = value; tryOuts[tryCount++] = way < 0; }
        }

        public void Shown(FilterQuery q, FilterGroup g, List<FilterValue> into)
        {
            into.Clear();
            Test(q.Values, q.Outs, q.Count, g.Index, false, from);
            foreach (var v in g.Values) if (q.State(v.Index) != 0 || (!v.Hidden && Meet(from, v.Set))) into.Add(v);
        }

        public bool Dead(FilterQuery q, FilterGroup g)
        {
            foreach (var v in g.Values) if ((!v.Hidden && Numbers[v.Index] > 0) || q.State(v.Index) != 0) return false;
            return true;
        }

        private static string Plain(string s)
        {
            var b = new StringBuilder(s.Length);
            foreach (char c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) b.Append(c);
                else if (b.Length > 0 && b[b.Length - 1] != ' ' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(' ');
            }
            return b.ToString().TrimEnd();
        }

        private static string[] StartsOf(string s)
        {
            var w = Plain(s).Split(' ');
            return Enumerable.Range(0, w.Length).Select(i => string.Concat(w.Skip(i))).ToArray();
        }

        private static int Hit(string[] starts, string typed)
        {
            for (int i = 0; i < starts.Length; i++) if (starts[i].StartsWith(typed, StringComparison.Ordinal)) return i;
            return -1;
        }

        public List<FilterValue> Search(string text)
        {
            string typed = Plain(text ?? "").Replace(" ", "");
            var found = new List<KeyValuePair<int, FilterValue>>();
            if (typed.Length == 0) return new List<FilterValue>();
            foreach (var v in Values)
            {
                int hit = Hit(v.Starts, typed), rank = hit >= 0 ? Math.Min(hit, 1) : Hit(v.OfStarts, typed) >= 0 ? 2 : 9;
                if (rank < 9) found.Add(new KeyValuePair<int, FilterValue>(rank + (v.Hidden ? 4 : 0), v));
            }
            return found.OrderBy(f => f.Key).ThenByDescending(f => f.Value.Group.Fixed ? found.First(o => o.Key == f.Key && o.Value.Group == f.Value.Group).Value.Size : f.Value.Size)
                        .ThenBy(f => f.Value.Index).Select(f => f.Value).ToList();
        }

        private static string Low(string s) { return s.Length == 0 ? s : char.ToLower(s[0]) + s.Substring(1); }

        public List<FilterLabel> Labels(FilterQuery q)
        {
            var labels = new List<FilterLabel>();
            int bottom = -1, top = -1;
            for (int i = 0; i < q.Values.Length; i++) if (Values[q.Values[i]].Min > 0) { if (q.Outs[i]) top = q.Values[i]; else bottom = q.Values[i]; }
            for (int i = 0; i < q.Values.Length; i++)
            {
                var v = Values[q.Values[i]];
                int[] all = { v.Index };
                if (v.Under >= 0 && !q.Outs[i]) all = Run(q, v);
                else if (bottom >= 0 && top >= 0 && (v.Index == bottom || v.Index == top)) all = new[] { bottom, top };
                if (all.Any(x => Array.IndexOf(q.Values, x) > i)) continue;
                string text;
                if (v.Under >= 0 && all.Length > 1) text = string.Format(all.Length > 2 ? Text("RangeTo", "{0} to {1}") : Text("RangeAnd", "{0} and {1}"), Values[all[0]].Label, Values[all[all.Length - 1]].Label);
                else if (all.Length > 1) text = string.Format(Text("RatedTo", "Rated {0} to {1}"), Values[bottom].Min, Values[top].Min - 1);
                else if (!q.Outs[i]) text = v.Long;
                else if (v.Id == "rating:No rating") text = Text("HasRating", "Has a user rating");
                else text = string.Format(Text("Not", "Not {0}"), v.Group.Id == "rating" ? Low(v.Long) : v.Long);
                labels.Add(new FilterLabel { Text = text, Values = all });
            }
            return labels;
        }

        private int[] Run(FilterQuery q, FilterValue v)
        {
            var years = v.Group.Values.Where(x => x.Under >= 0).Reverse().ToList();
            int a = years.IndexOf(v), b = a;
            while (a > 0 && q.State(years[a - 1].Index) > 0) a--;
            while (b < years.Count - 1 && q.State(years[b + 1].Index) > 0) b++;
            return years.GetRange(a, b - a + 1).Select(x => x.Index).ToArray();
        }

        public string About(FilterQuery q, FilterGame g)
        {
            switch (q.Sort)
            {
                case FilterSort.LastPlayed: return g.LastPlayed > 0 ? string.Format(Text("LastPlayedOn", "Last played {0}"), Day(g.LastPlayed)) : Text("NotPlayed", "Not played");
                case FilterSort.Added: return g.Added > 0 ? string.Format(Text("AddedOn", "Added {0}"), Day(g.Added)) : "";
                case FilterSort.Released: return g.Year > 0 ? g.Year.ToString(CultureInfo.InvariantCulture) : "";
                case FilterSort.User: return g.User <= 0 ? Text("NoUserRating", "No user rating") : string.Format(g.RatedOnSteam ? Text("OnSteam", "{0}% on Steam") : Text("UserRatingIs", "User rating {0}"), g.User);
                case FilterSort.Critic: return g.Critic > 0 ? string.Format(Text("CriticRatingIs", "Critic rating {0}"), g.Critic) : Text("NoCritic", "No critic rating");
                case FilterSort.Size:
                    if (g.Size <= 0) return Text("SizeUnknown", "Size not known");
                    return g.Size >= 1000000000L ? (g.Size / 1e9).ToString(g.Size >= 10000000000L ? "0" : "0.0", CultureInfo.CurrentCulture) + " GB" : Math.Max(1, (long)Math.Round(g.Size / 1e6)) + " MB";
            }
            if (g.Seconds < 60) return g.Played ? Text("PlayedRow", "Played") : Text("NotPlayed", "Not played");
            long minutes = g.Seconds / 60;
            return minutes < 60 ? string.Format(Text("MinPlayed", "{0} min played"), minutes) : string.Format(Text("HoursPlayed", "{0} h played"), (long)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero));
        }

        private static string Day(long ticks) { return new DateTime(ticks).ToString("d MMM yyyy", CultureInfo.CurrentUICulture); }
    }
}
