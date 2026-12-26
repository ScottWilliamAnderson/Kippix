using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace KippixHelper
{
    /// <summary>
    /// settings.json's text, the same as JavaScriptSerializer makes of the whole of the settings. The presets and the
    /// wishlist (97% of it) keep their text between saves. Nothing has to say they changed: each save compares every value in
    /// them with the copy their text was made from.
    /// </summary>
    internal sealed class SettingsText
    {
        private static readonly string[] Names = { "Presets", "GamePreset", "StoreWishlist", "PresetBase" };
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);   // (as File.WriteAllText)

        private string json;
        private readonly List<KeyValuePair<int, Section>> places = new List<KeyValuePair<int, Section>>();   // where a "null" in json stands for a section

        /// <summary>One section: a copy nothing else holds, so a worker can turn it into text.</summary>
        private sealed class Section
        {
            internal object Copy;
            private byte[] text;
            internal byte[] Text { get { return text ?? (text = Utf8.GetBytes(Json(Copy))); } }   // (only asked for while a write holds its lock)
        }

        private static string Json(object o) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o); }

        /// <summary>All of it turned into text here and now.</summary>
        internal static SettingsText Whole(HelperSettings s) { return new SettingsText { json = Json(s) }; }

        /// <summary>The sections as they were at the last save (UI thread only).</summary>
        internal sealed class Cache
        {
            private Section presets, game, wishes, fields;

            internal SettingsText Take(HelperSettings s)
            {
                if (!Comparable) return Whole(s);
                if (presets == null || !Same((Dictionary<string, PresetSlot>)presets.Copy, s.Presets, Same)) presets = new Section { Copy = CopyOf(s.Presets, x => x.Copy()) };
                if (game == null || !Same((PresetSlot)game.Copy, s.GamePreset)) game = new Section { Copy = s.GamePreset == null ? null : s.GamePreset.Copy() };
                if (wishes == null || !Same((List<WishItem>)wishes.Copy, s.StoreWishlist)) wishes = new Section { Copy = CopyOf(s.StoreWishlist) };
                if (fields == null || (string)fields.Copy != s.PresetBase) fields = new Section { Copy = s.PresetBase };
                var rest = s.ShallowCopy();
                rest.Presets = null; rest.GamePreset = null; rest.StoreWishlist = null; rest.PresetBase = null;
                var t = new SettingsText { json = Json(rest) };
                return t.Place(presets, game, wishes, fields) ? t : Whole(s);
            }
        }

        /// <summary>Finds the sections' own keys: only the outermost object's, never text in a setting that looks like one.</summary>
        private bool Place(params Section[] sections)
        {
            int depth = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
                else if (c == '"')
                {
                    int start = i + 1;
                    for (i = start; json[i] != '"'; i++) if (json[i] == '\\') i++;
                    if (depth != 1 || json[i + 1] != ':') continue;
                    int n = Array.FindIndex(Names, x => x.Length == i - start && string.CompareOrdinal(json, start, x, 0, x.Length) == 0);
                    if (n >= 0 && string.CompareOrdinal(json, i + 2, "null", 0, 4) == 0) places.Add(new KeyValuePair<int, Section>(i + 2, sections[n]));
                }
            }
            return places.Count == Names.Length;
        }

        internal void WriteTo(string path)
        {
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                int from = 0;
                foreach (var p in places)
                {
                    Put(f, Utf8.GetBytes(json.Substring(from, p.Key - from)));
                    Put(f, p.Value.Text);
                    from = p.Key + 4;
                }
                Put(f, Utf8.GetBytes(json.Substring(from)));
            }
        }

        private static void Put(Stream f, byte[] b) { f.Write(b, 0, b.Length); }

        // ---- the comparing: every field there is. One added to these classes and not here: Comparable is false, and every save is Whole ----

        private static readonly bool Comparable = Plain(typeof(PresetSlot), 7) && Plain(typeof(WishItem), 21);

        private static bool Plain(Type t, int fields)
        {
            var all = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return all.Length == fields && t.GetProperties().Length == 0
                && all.All(f => f.FieldType == typeof(string) || f.FieldType.IsValueType || (f.FieldType == typeof(Dictionary<string, string>) && t == typeof(PresetSlot)));
        }

        private static bool Same(PresetSlot a, PresetSlot b)
        {
            if (a == null || b == null) return a == b;
            return a.Chosen == b.Chosen && a.Own == b.Own && a.Cur == b.Cur && a.Fp == b.Fp && a.Custom == b.Custom && a.CustomFrom == b.CustomFrom
                && Same(a.Saved, b.Saved, string.Equals);
        }

        private static bool Same(WishItem a, WishItem b)
        {
            if (a == null || b == null) return a == b;
            return a.ItadId == b.ItadId && a.SteamAppId == b.SteamAppId && a.Name == b.Name && a.Image == b.Image && a.Link == b.Link
                && a.AddedPrice == b.AddedPrice && a.Currency == b.Currency && Same(a.Added, b.Added) && a.Store == b.Store && a.Id == b.Id
                && a.PriceText == b.PriceText && a.TargetPrice == b.TargetPrice && a.TargetCurrency == b.TargetCurrency
                && a.ImportedFrom == b.ImportedFrom && a.OnSteam == b.OnSteam && a.SteamTries == b.SteamTries && a.GogId == b.GogId
                && Same(a.ReleaseDate, b.ReleaseDate) && a.ReleaseText == b.ReleaseText && a.ComingSoon == b.ComingSoon
                && Same(a.ReleaseCheckedAt, b.ReleaseCheckedAt);
        }

        private static bool Same(DateTime? a, DateTime? b)
        {
            if (a == null || b == null) return a == null && b == null;
            return a.Value.Ticks == b.Value.Ticks && a.Value.Kind == b.Value.Kind;   // (== leaves out the kind, and the text depends on it)
        }

        private static bool Same(List<WishItem> a, List<WishItem> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            int i = 0;
            foreach (var w in b) if (!Same(a[i++], w)) return false;   // (foreach: a list changed meanwhile throws, and the save tries again)
            return true;
        }

        private static bool Same<T>(Dictionary<string, T> a, Dictionary<string, T> b, Func<T, T, bool> same)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            using (var x = a.GetEnumerator())   // (side by side: the order is part of the text)
                foreach (var y in b)
                    if (!x.MoveNext() || x.Current.Key != y.Key || !same(x.Current.Value, y.Value)) return false;
            return true;
        }

        private static List<WishItem> CopyOf(List<WishItem> l)
        {
            if (l == null) return null;
            var copy = new List<WishItem>(l.Count);
            foreach (var w in l) copy.Add(w == null ? null : w.Copy());
            return copy;
        }

        internal static Dictionary<string, T> CopyOf<T>(Dictionary<string, T> d, Func<T, T> one) where T : class
        {
            if (d == null) return null;
            var copy = new Dictionary<string, T>(d.Count, d.Comparer);
            foreach (var kv in d) copy.Add(kv.Key, kv.Value == null ? null : one(kv.Value));
            return copy;
        }
    }
}
