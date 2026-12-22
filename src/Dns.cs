using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Sesame
{
    /// <summary>Looks names up over HTTPS, so that the provider can neither read nor change the answer.</summary>
    public sealed class Resolver
    {
        // Only addresses: a name would have to be looked up first
        public static readonly string[] Servers = { "1.1.1.1", "8.8.8.8", "185.222.222.222" };

        private sealed class Entry { public IPAddress[] Addresses; public DateTime Until; }

        private readonly ConcurrentDictionary<string, Entry> cache = new ConcurrentDictionary<string, Entry>();
        private readonly string first;
        private readonly bool allowSystem;
        public Action<string> Log = delegate { };
        /// <summary>Names with a fixed address, for the tests.</summary>
        public readonly Dictionary<string, IPAddress> Fixed = new Dictionary<string, IPAddress>();

        public Resolver(string server, bool allowSystem)
        {
            first = server;
            this.allowSystem = allowSystem;
        }

        public async Task<IPAddress[]> Resolve(string host)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host.Trim('[', ']'), out literal)) return new[] { literal };
            host = host.TrimEnd('.').ToLowerInvariant();
            if (Fixed.TryGetValue(host, out literal)) return new[] { literal };
            if (first == "system" || host.IndexOf('.') < 0 || host.EndsWith(".local") || host.EndsWith(".lan") || host.EndsWith(".home.arpa"))
                return await SystemLookup(host).ConfigureAwait(false);
            Entry entry;
            if (cache.TryGetValue(host, out entry) && entry.Until > DateTime.UtcNow) return entry.Addresses;
            bool answered = false;
            foreach (string server in new[] { first }.Concat(Servers).Distinct())
            {
                try
                {
                    int ttl = 300;
                    var found = Read(await Ask(server, Question(host, 1)).ConfigureAwait(false), 1, ref ttl);
                    if (found.Count == 0) found = Read(await Ask(server, Question(host, 28)).ConfigureAwait(false), 28, ref ttl);
                    answered = true;
                    if (found.Count == 0) break;
                    if (cache.Count > 5000) cache.Clear();
                    cache[host] = new Entry { Addresses = found.ToArray(), Until = DateTime.UtcNow.AddSeconds(Math.Max(60, Math.Min(3600, ttl))) };
                    return found.ToArray();
                }
                catch (Exception e)
                {
                    Log("DNS " + server + ": " + e.Message);
                }
            }
            if (!answered && allowSystem)
            {
                Log("DNS: no encrypted server answers, asking the one of Windows for " + host);
                return await SystemLookup(host).ConfigureAwait(false);
            }
            throw new IOException("No address found for " + host);
        }

        public static async Task<IPAddress[]> SystemLookup(string host)
        {
            var all = await System.Net.Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
            return all.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
        }

        private static async Task<byte[]> Ask(string server, byte[] question)
        {
            string text = Convert.ToBase64String(question).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var request = (HttpWebRequest)WebRequest.Create("https://" + server + "/dns-query?dns=" + text);
            // Never through the proxy of Windows: that may be this program
            request.Proxy = null;
            request.Accept = "application/dns-message";
            request.AllowAutoRedirect = false;
            var answer = request.GetResponseAsync();
            if (await Task.WhenAny(answer, Task.Delay(4000)).ConfigureAwait(false) != answer)
            {
                request.Abort();
                Proxy.Forget(answer);
                throw new TimeoutException("no answer");
            }
            using (var response = await answer.ConfigureAwait(false))
            using (var stream = response.GetResponseStream())
            using (var memory = new MemoryStream())
            {
                await stream.CopyToAsync(memory).ConfigureAwait(false);
                return memory.ToArray();
            }
        }

        public static byte[] Question(string host, int type)
        {
            // The id is 0, as RFC 8484 recommends it
            var q = new List<byte> { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
            string ascii = new System.Globalization.IdnMapping().GetAscii(host);
            foreach (string label in ascii.Split('.'))
            {
                if (label.Length == 0 || label.Length > 63) throw new FormatException("Not a name: " + host);
                q.Add((byte)label.Length);
                foreach (char c in label) q.Add((byte)c);
            }
            q.AddRange(new byte[] { 0, 0, (byte)type, 0, 1 });
            return q.ToArray();
        }

        public static List<IPAddress> Read(byte[] d, int type, ref int ttl)
        {
            var found = new List<IPAddress>();
            if (d.Length < 12) throw new FormatException("the answer is too short");
            int code = d[3] & 15;
            if (code != 0 && code != 3) throw new FormatException("the answer is error " + code);
            int questions = d[4] << 8 | d[5], answers = d[6] << 8 | d[7], p = 12;
            for (int i = 0; i < questions; i++) p = SkipName(d, p) + 4;
            for (int i = 0; i < answers; i++)
            {
                p = SkipName(d, p);
                if (p + 10 > d.Length) throw new FormatException("the answer is cut off");
                int kind = d[p] << 8 | d[p + 1], size = d[p + 8] << 8 | d[p + 9];
                int life = (d[p + 4] & 127) << 24 | d[p + 5] << 16 | d[p + 6] << 8 | d[p + 7];
                p += 10;
                if (p + size > d.Length) throw new FormatException("the answer is cut off");
                if (kind == type && size == (type == 1 ? 4 : 16))
                {
                    var bytes = new byte[size];
                    Buffer.BlockCopy(d, p, bytes, 0, size);
                    found.Add(new IPAddress(bytes));
                    ttl = Math.Min(ttl, life);
                }
                p += size;
            }
            return found;
        }

        private static int SkipName(byte[] d, int p)
        {
            while (true)
            {
                if (p >= d.Length) throw new FormatException("the answer is cut off");
                if (d[p] == 0) return p + 1;
                if ((d[p] & 0xC0) == 0xC0) return p + 2;
                p += d[p] + 1;
            }
        }
    }
}
