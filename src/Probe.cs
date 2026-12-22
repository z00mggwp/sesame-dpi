using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace Sesame
{
    public enum Verdict { Works, CutOff, Silent, WrongCertificate, NoAddress, NotReachable }

    public sealed class Finding
    {
        public bool SystemDns;
        public Method Method;
        public Verdict Verdict;
        public int Milliseconds;
    }

    /// <summary>Tries the methods one after the other with a real, checked TLS connection.</summary>
    public static class Probe
    {
        public static async Task<List<Finding>> Run(string host, Resolver resolver, int patienceMs, Action<Finding> found, int port = 443, RemoteCertificateValidationCallback check = null)
        {
            var results = new List<Finding>();
            // First as it would be without this program
            var plans = new List<Finding> { new Finding { SystemDns = true, Method = Method.None }, new Finding { Method = Method.None } };
            plans.AddRange(Methods.Order.Select(m => new Finding { Method = m }));
            foreach (var plan in plans)
            {
                await One(plan, host, resolver, patienceMs, port, check).ConfigureAwait(false);
                results.Add(plan);
                found(plan);
            }
            return results;
        }

        private static async Task One(Finding f, string host, Resolver resolver, int patienceMs, int port, RemoteCertificateValidationCallback check)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            IPAddress address;
            try { address = (f.SystemDns ? await Resolver.SystemLookup(host).ConfigureAwait(false) : await resolver.Resolve(host).ConfigureAwait(false))[0]; }
            catch (Exception) { f.Verdict = Verdict.NoAddress; return; }
            using (var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true })
            {
                var connecting = Task.Factory.FromAsync(socket.BeginConnect(address, port, null, null), socket.EndConnect);
                if (await Task.WhenAny(connecting, Task.Delay(5000)).ConfigureAwait(false) != connecting || connecting.IsFaulted)
                {
                    Proxy.Forget(connecting);
                    f.Verdict = Verdict.NotReachable;
                    return;
                }
                using (var tls = new SslStream(new FirstWrite(socket, f.Method), false, check))
                {
                    // In a task of its own: if the connection is cut very soon, the error comes at once and not from the task
                    var shaking = Task.Run(() => tls.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false));
                    if (await Task.WhenAny(shaking, Task.Delay(patienceMs)).ConfigureAwait(false) != shaking)
                    {
                        Proxy.Forget(shaking);
                        f.Verdict = Verdict.Silent;
                        return;
                    }
                    try
                    {
                        await shaking.ConfigureAwait(false);
                        f.Verdict = Verdict.Works;
                        f.Milliseconds = (int)clock.ElapsedMilliseconds;
                    }
                    catch (AuthenticationException e)
                    {
                        // Without an inner error it is the certificate that is not accepted
                        f.Verdict = e.InnerException == null ? Verdict.WrongCertificate : Verdict.CutOff;
                    }
                    catch (IOException) { f.Verdict = Verdict.CutOff; }
                }
            }
        }

        /// <summary>A connection that sends its first message with a method, and the rest as it is.</summary>
        private sealed class FirstWrite : NetworkStream
        {
            private readonly Socket socket;
            private readonly Method method;
            private bool done;

            public FirstWrite(Socket socket, Method method) : base(socket, false) { this.socket = socket; this.method = method; }

            private bool Special(byte[] d, int offset, int count)
            {
                if (done) return false;
                done = true;
                var data = d.Skip(offset).Take(count).ToArray();
                Hello hello;
                if (Hello.Parse(data, count, out hello) != HelloState.Ok) return false;
                Proxy.Send(socket, Methods.Build(method, data, count, hello), 1).GetAwaiter().GetResult();
                return true;
            }

            public override void Write(byte[] d, int offset, int count) { if (!Special(d, offset, count)) base.Write(d, offset, count); }

            public override IAsyncResult BeginWrite(byte[] d, int offset, int count, AsyncCallback callback, object state)
            {
                return Special(d, offset, count) ? base.BeginWrite(d, offset, 0, callback, state) : base.BeginWrite(d, offset, count, callback, state);
            }

            public override Task WriteAsync(byte[] d, int offset, int count, CancellationToken token)
            {
                return Special(d, offset, count) ? Task.FromResult(0) : base.WriteAsync(d, offset, count, token);
            }
        }
    }
}
