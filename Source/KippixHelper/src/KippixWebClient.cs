using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;

namespace KippixHelper
{
    /// <summary>
    /// A WebClient that asks for gzip and gives up on a dead connection (.NET's own waits 100 s for an answer, then 300 s
    /// for each read). answerMs runs until the answer starts, stallMs only while nothing arrives: slow but moving is fine.
    /// </summary>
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

        /// <summary>The server said there's no such thing (asking again won't help).</summary>
        public static bool NotThere(Exception ex)
        {
            var w = ex as WebException;
            var r = w != null ? w.Response as HttpWebResponse : null;
            return r != null && (r.StatusCode == HttpStatusCode.NotFound || r.StatusCode == HttpStatusCode.Gone);
        }

        /// <summary>Nothing came back at all: offline, no such host, cut off or too slow.</summary>
        public static bool NoAnswer(Exception ex)
        {
            var w = ex as WebException;
            return w != null && w.Response == null;
        }
    }

    /// <summary>
    /// Hosts that kept a picture waiting for nothing: left alone for 30 s, so its other addresses there (and the rest of the
    /// queue) don't each wait the full time too. Over sooner when the host answers anything or the network changes.
    /// </summary>
    internal static class WebHosts
    {
        private const int DownMs = 30000;
        private const int QuickMs = 1000;   // a failure this fast costs nothing to try again
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static readonly Dictionary<string, long> downUntil = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, long> answeredAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static int changes;

        static WebHosts()
        {
            try { NetworkChange.NetworkAddressChanged += (s, e) => NetworkChanged(); } catch (Exception) { }
        }

        public static long Now { get { return clock.ElapsedMilliseconds; } }

        /// <summary>Goes up each time Windows' network changes (Wi-Fi back, another network).</summary>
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

        /// <summary>A request begun at <paramref name="began"/> failed. Only a host that stayed silent all that time counts as down.</summary>
        public static void Failed(string host, WebException ex, long began)
        {
            if (ex.Response != null) { Answered(host); return; }   // (a 404 is an answer)
            if (ex.Status != WebExceptionStatus.Timeout && ex.Status != WebExceptionStatus.ConnectFailure && ex.Status != WebExceptionStatus.NameResolutionFailure) return;
            if (Now - began < QuickMs) return;
            long at;
            lock (downUntil)
                if (!answeredAt.TryGetValue(host, out at) || at < began) downUntil[host] = Now + DownMs;
        }
    }
}
