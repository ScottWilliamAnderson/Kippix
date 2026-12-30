using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace KippixHelper
{
    internal sealed class FilterData
    {
        private sealed class Known { public int[] Tags; public int Rating; }

        public readonly Dictionary<string, FilterTagPlace> Places = new Dictionary<string, FilterTagPlace>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> tags = new List<string>();
        private readonly Dictionary<Guid, Known> games = new Dictionary<Guid, Known>();
        private readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> same = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), genres = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            platforms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private bool filed;

        private static readonly KeyValuePair<string, string[]>[] Players =
        {
            Of("Single player", "Single Player"), Of("Local multiplayer", "Shared/Split Screen", "Shared/Split Screen Pvp", "Shared/Split Screen Co-Op"), Of("Local co-op", "Shared/Split Screen Co-Op"),
            Of("Online multiplayer", "Online Pvp", "Online Co-Op", "MMO"), Of("Online co-op", "Online Co-Op"), Of("PvP", "Pvp", "Online Pvp", "Shared/Split Screen Pvp", "LAN Pvp"), Of("Cross-platform", "Cross-Platform Multiplayer")
        };
        private static KeyValuePair<string, string[]> Of(string name, params string[] features) { return new KeyValuePair<string, string[]>(name, features); }

        public static FilterData Read(string path)
        {
            var d = new FilterData();
            if (path == null || !File.Exists(path)) return d;
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(path));
            foreach (object o in (IEnumerable)root["tags"])
            {
                var t = (object[])o;
                string name = (string)t[0];
                d.tags.Add(name);
                d.names[name] = name;
                d.Places[name] = new FilterTagPlace { Group = (string)t[1] ?? "feature", Hidden = Convert.ToInt32(t[2]) != 0 };
            }
            Copy(root, "same", d.same); Copy(root, "genres", d.genres); Copy(root, "platforms", d.platforms);
            foreach (var g in (Dictionary<string, object>)root["games"])
            {
                Guid id;
                if (!Guid.TryParse(g.Key, out id)) continue;
                var game = (Dictionary<string, object>)g.Value;
                object rating;
                d.games[id] = new Known { Tags = ((object[])game["t"]).Select(Convert.ToInt32).ToArray(), Rating = game.TryGetValue("r", out rating) ? Convert.ToInt32(rating) : 0 };
            }
            if (d.games.Values.Any(g => g.Tags.Where((x, i) => i % 2 == 0).Any(x => x < 0 || x >= d.tags.Count))) throw new FormatException("a tag number that isn't there");
            d.filed = true;
            return d;
        }

        private static void Copy(Dictionary<string, object> root, string name, Dictionary<string, string> into)
        {
            object o;
            if (root.TryGetValue(name, out o)) foreach (var p in (Dictionary<string, object>)o) into[p.Key] = (string)p.Value;
        }

        private static string Said(Dictionary<string, string> words, string name) { string s; return words.TryGetValue(name, out s) ? s : name; }

        public void Fill(FilterGame g, IEnumerable<string> playniteTags, IEnumerable<string> playniteGenres, ICollection<string> features, string platform)
        {
            Known known;
            if (games.TryGetValue(g.Id, out known))
            {
                for (int i = 0; i + 1 < known.Tags.Length; i += 2) g.Tags.Add(new KeyValuePair<string, int>(tags[known.Tags[i]], known.Tags[i + 1]));
                if (known.Rating > 0) { g.User = known.Rating; g.RatedOnSteam = true; }
            }
            if (g.Tags.Count == 0)
            {
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string t in playniteTags)
                {
                    string name;
                    if (names.TryGetValue(Said(same, t), out name) && found.Add(name)) g.Tags.Add(new KeyValuePair<string, int>(name, 40));
                }
                if (found.Count == 0)
                    foreach (string t in playniteGenres)
                    {
                        string name = Said(genres, t);
                        if (!found.Add(name)) continue;
                        FilterTagPlace p;
                        lock (Places) if (!Places.TryGetValue(name, out p)) Places[name] = new FilterTagPlace { Group = "genre" };
                        g.Tags.Add(new KeyValuePair<string, int>(name, 100));
                    }
            }
            foreach (var p in Players) if (p.Value.Any(features.Contains)) g.Players.Add(p.Key);
            if (features.Contains("Full Controller Support"))
            {
                lock (Places) if (!Places.ContainsKey("Full Controller Support")) Places["Full Controller Support"] = new FilterTagPlace { Group = "feature" };
                g.Tags.RemoveAll(t => t.Key == "Full Controller Support");
                g.Tags.Add(new KeyValuePair<string, int>("Full Controller Support", 0));
            }
            g.PlatformFull = platform ?? "";
            g.Platform = Said(platforms, g.PlatformFull);
        }

        public bool HasFile { get { return filed; } }
    }
}
