using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;

namespace KippixHelper
{
    internal class KippixWebClient : WebClient
    {
        private readonly int answerMs, stallMs;

        public KippixWebClient(int answerMs = 8000, int stallMs = 10000)
        {
            this.answerMs = answerMs;
            this.stallMs = stallMs;
        }

        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            if (r != null) r.Timeout = answerMs;
            var h = r as HttpWebRequest;
            if (h != null)
            {
                h.ReadWriteTimeout = stallMs;
                h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            }
            return r;
        }

        protected override WebResponse GetWebResponse(WebRequest request)
        {
            var r = base.GetWebResponse(request);
            WebHosts.Answered(request.RequestUri.Host);
            return r;
        }

        public static bool NotThere(Exception ex)
        {
            var w = ex as WebException;
            var r = w != null ? w.Response as HttpWebResponse : null;
            return r != null && (r.StatusCode == HttpStatusCode.NotFound || r.StatusCode == HttpStatusCode.Gone);
        }

        public static bool NoAnswer(Exception ex)
        {
            var w = ex as WebException;
            return w != null && w.Response == null;
        }
    }

    internal static class WebHosts
    {
        private const int DownMs = 30000;
        private const int QuickMs = 1000;
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static readonly Dictionary<string, long> downUntil = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> answeredAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static int changes;

        static WebHosts()
        {
            try { NetworkChange.NetworkAddressChanged += (s, e) => NetworkChanged(); } catch (Exception) { }
        }

        public static long Now { get { return clock.ElapsedMilliseconds; } }

        public static int Changes { get { return Volatile.Read(ref changes); } }

        private static void NetworkChanged()
        {
            Interlocked.Increment(ref changes);
            lock (downUntil) downUntil.Clear();
        }

        public static bool Down(string host)
        {
            long until;
            lock (downUntil) return downUntil.TryGetValue(host, out until) && Now < until;
        }

        public static void Answered(string host)
        {
            lock (downUntil) { answeredAt[host] = Now; downUntil.Remove(host); }
        }

        public static void Failed(string host, WebException ex, long began)
        {
            if (ex.Response != null) { Answered(host); return; }
            if (ex.Status != WebExceptionStatus.Timeout && ex.Status != WebExceptionStatus.ConnectFailure && ex.Status != WebExceptionStatus.NameResolutionFailure) return;
            if (Now - began < QuickMs) return;
            long at;
            lock (downUntil)
                if (!answeredAt.TryGetValue(host, out at) || at < began) downUntil[host] = Now + DownMs;
        }
    }
}
