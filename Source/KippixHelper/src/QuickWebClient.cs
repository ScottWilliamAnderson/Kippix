using System;
using System.IO;
using System.Net;

namespace KippixShared
{
    internal class QuickWebClient : WebClient
    {
        private readonly int answerMs, stallMs;
        private bool gzip = true;

        public QuickWebClient(int answerMs = 8000, int stallMs = 10000) { this.answerMs = answerMs; this.stallMs = stallMs; }

        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            r.Timeout = answerMs;
            var h = r as HttpWebRequest;
            if (h != null)
            {
                h.ReadWriteTimeout = stallMs;
                if (gzip) h.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            }
            return r;
        }

        // .NET keeps the half of a cut-off download and says nothing
        public void DownloadWhole(string url, string file)
        {
            gzip = false;   // unpacking hides the length
            DownloadFile(url, file);
            long want, got = new FileInfo(file).Length;
            if (got == 0 || (long.TryParse(ResponseHeaders[HttpResponseHeader.ContentLength], out want) && got != want)) throw new WebException("cut off after " + got + " bytes");
        }
    }
}
