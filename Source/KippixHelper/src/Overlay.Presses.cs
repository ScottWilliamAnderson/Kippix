using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace KippixOverlay
{
    internal sealed class PressCounter
    {
        private const int LT = 1 << 16, RT = 1 << 17, Buttons = 18, Speeds = 4, Travels = 4;
        private static readonly string[] ButtonNames = { "up", "down", "left", "right", "menu", "view", "l3", "r3", "lb", "rb", null, null, "a", "b", "x", "y", "lt", "rt" };
        private static readonly string[] TravelNames = { "ltTravel", "rtTravel", "lsTravel", "rsTravel" };
        private static readonly long LongestGap = TimeSpan.FromSeconds(3).Ticks, ShortestSession = TimeSpan.FromSeconds(30).Ticks, StillPlaying = TimeSpan.FromSeconds(60).Ticks;
        private static readonly object fileGate = new object();

        internal sealed class Session
        {
            public Guid Id;
            public string Name;
            public long Ticks, ActiveTicks, LastInput;
            public readonly int[] Counts = new int[Buttons + Travels * Speeds];
        }

        private readonly long[] restAt = new long[Travels];
        private readonly bool[] far = new bool[Travels], beenFar = new bool[Travels];
        private readonly int[] turn = new int[2];
        private int heldBefore;
        private bool away = true;
        private volatile bool touched;

        private readonly Dictionary<Guid, Session> sessions = new Dictionary<Guid, Session>();
        private volatile Session front;
        private long frontAt;

        public void Read(ushort buttons, byte lt, byte rt, int lx, int ly, int rx, int ry, long now)
        {
            Session s = front;
            if (s == null) { away = true; return; }
            int[] n = s.Counts;
            if (away)
            {
                away = false;
                n = null;
                heldBefore = turn[0] = turn[1] = 0;
                for (int i = 0; i < Travels; i++) { restAt[i] = now; far[i] = beenFar[i] = false; }
            }

            int held = buttons;
            if (Pulled(0, lt, (heldBefore & LT) != 0)) held |= LT;
            if (Pulled(1, rt, (heldBefore & RT) != 0)) held |= RT;
            int down = held & ~heldBefore;
            heldBefore = held;
            bool moved = held != 0;
            if (n != null) for (int i = 0; down != 0; i++, down >>= 1) if ((down & 1) != 0) n[i]++;

            Travel(n, 0, lt, 30, 150, 200, now);
            Travel(n, 1, rt, 30, 150, 200, now);
            moved |= Travel(n, 2, (long)lx * lx + (long)ly * ly, 12000L * 12000, 24000L * 24000, 28000L * 28000, now);
            moved |= Travel(n, 3, (long)rx * rx + (long)ry * ry, 12000L * 12000, 24000L * 24000, 28000L * 28000, now);
            if (moved) touched = true;
        }

        // from where the trigger last turned, so a finger that stays on it still counts
        private bool Pulled(int which, int at, bool was)
        {
            turn[which] = was ? Math.Max(turn[which], at) : Math.Min(turn[which], at);
            bool on = was ? at > 30 && at > turn[which] - Math.Min(60, turn[which] / 2) : at > 40 && at >= turn[which] + 30;
            if (on != was) turn[which] = at;
            return on;
        }

        private bool Travel(int[] n, int which, long at, long rest, long back, long end, long now)
        {
            if (at <= rest) { restAt[which] = now; far[which] = beenFar[which] = false; return false; }
            if (at <= back && beenFar[which]) { restAt[which] = now; far[which] = false; }
            else if (at >= end && !far[which])
            {
                far[which] = beenFar[which] = true;
                long ms = (now - restAt[which]) / TimeSpan.TicksPerMillisecond;
                // 50, 100 and 200 ms, plus the one reading (~16 ms) by which the arrival is seen late
                if (n != null) n[Buttons + which * Speeds + (ms < 66 ? 0 : ms < 116 ? 1 : ms < 216 ? 2 : 3)]++;
            }
            return true;
        }

        public void Front(Guid id, string name, long now)
        {
            lock (sessions)
            {
                Session was = front, s = null;
                bool input = touched;
                touched = false;
                if (was != null)
                {
                    long gap = Math.Max(0, Math.Min(now - frontAt, LongestGap));
                    if (input) was.LastInput = now;
                    was.Ticks += gap;
                    if (was.LastInput != 0 && now - was.LastInput <= StillPlaying) was.ActiveTicks += gap;
                }
                frontAt = now;
                if (id != Guid.Empty && !sessions.TryGetValue(id, out s)) sessions[id] = s = new Session { Id = id, Name = name ?? "" };
                front = s;
            }
        }

        public Session Take(Guid id)
        {
            lock (sessions)
            {
                Session s;
                if (!sessions.TryGetValue(id, out s)) return null;
                sessions.Remove(id);
                if (front == s) front = null;
                return s;
            }
        }

        public List<Session> TakeAll()
        {
            lock (sessions)
            {
                var all = sessions.Values.ToList();
                sessions.Clear();
                front = null;
                return all;
            }
        }

        internal static string Line(Session s, DateTime ended)
        {
            if (s == null || s.Ticks < ShortestSession) return null;
            bool used = s.Counts.Where((x, i) => i >= Buttons || ButtonNames[i] != null).Any(x => x > 0);
            var line = new Dictionary<string, object>
            {
                { "game", s.Id.ToString() }, { "name", s.Name }, { "ended", ended.ToString("yyyy-MM-ddTHH:mm") }, { "minutes", Minutes(s.Ticks) },
                { "active", Minutes(s.ActiveTicks) }, { "pad", used }
            };
            if (used)
            {
                for (int i = 0; i < Buttons; i++) if (ButtonNames[i] != null) line[ButtonNames[i]] = s.Counts[i];
                for (int i = 0; i < Travels; i++) line[TravelNames[i]] = s.Counts.Skip(Buttons + i * Speeds).Take(Speeds).ToArray();
            }
            return new JavaScriptSerializer().Serialize(line);
        }

        private static double Minutes(long ticks) { return Math.Round(TimeSpan.FromTicks(ticks).TotalMinutes, 1); }

        public static void Save(string file, IEnumerable<Session> done)
        {
            var lines = done.Select(s => Line(s, DateTime.Now)).Where(l => l != null).ToList();
            if (lines.Count > 0) lock (fileGate) File.AppendAllLines(file, lines);
        }
    }
}
