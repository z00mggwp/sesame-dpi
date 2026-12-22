using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sesame
{
    public enum Outcome { Open, Done, Blocked, Failed }

    public sealed class Connection
    {
        public string Host;
        /// <summary>The program that has opened it.</summary>
        public string App = "";
        public int Port;
        public Method Method;
        public bool Direct;
        public int Tries;
        public long Up, Down;
        public Outcome State;
        public DateTime Started = DateTime.Now;
    }

    /// <summary>
    /// A proxy (HTTP and SOCKS5 on one port) only for this computer. It passes everything on
    /// as it is, except the first message of a TLS connection, which is sent in pieces.
    /// </summary>
    public sealed class Proxy
    {
        private const int Size = 32768;
        private readonly Settings settings;
        private readonly Resolver resolver;
        private readonly HashSet<Socket> open = new HashSet<Socket>();
        private TcpListener listener;

        public Action<Connection> Changed = delegate { };
        public Action<string> Log = delegate { };
        public int PauseMs = 1;
        public long Up, Down;

        public Proxy(Settings settings, Resolver resolver)
        {
            this.settings = settings;
            this.resolver = resolver;
        }

        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public void Start(int port)
        {
            // Only this computer may use it. Never change this to Any: it would be an open proxy
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Server.ExclusiveAddressUse = true;
            listener.Start(200);
            Forget(Accept(listener));
        }

        public void Stop()
        {
            var l = listener;
            if (l == null) return;
            l.Stop();
            lock (open)
            {
                foreach (var s in open) s.Close();
                open.Clear();
            }
        }

        public static void Forget(Task task)
        {
            task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        private async Task Accept(TcpListener l)
        {
            while (true)
            {
                Socket client;
                try { client = await l.AcceptSocketAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
                catch (SocketException) { if (!l.Server.IsBound) return; continue; }
                Forget(Task.Run(() => Serve(client)));
            }
        }

        private void Keep(Socket s) { lock (open) open.Add(s); }

        private void Close(Socket s)
        {
            if (s == null) return;
            lock (open) open.Remove(s);
            s.Close();
        }

        private async Task Serve(Socket client)
        {
            Keep(client);
            var connection = new Connection();
            try
            {
                client.NoDelay = true;
                connection.App = Apps.Of((IPEndPoint)client.RemoteEndPoint, Port);
                var stream = new NetworkStream(client, false);
                var first = new byte[1];
                if (await stream.ReadAsync(first, 0, 1).ConfigureAwait(false) == 0) return;
                if (first[0] == 5) await Socks(client, stream, connection).ConfigureAwait(false);
                else if (first[0] >= 'A' && first[0] <= 'Z') await Http(client, stream, first[0], connection).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is ObjectDisposedException || e is SocketException || e is FormatException)) Log(e.ToString());
                if (connection.Host != null && connection.State == Outcome.Open)
                    connection.State = connection.Down > 0 ? Outcome.Done : Outcome.Failed;
            }
            finally
            {
                Close(client);
                if (connection.Host != null)
                {
                    if (connection.State == Outcome.Open) connection.State = Outcome.Done;
                    Changed(connection);
                }
            }
        }

        private static async Task<byte[]> Exactly(Stream s, int n)
        {
            var d = new byte[n];
            for (int have = 0; have < n;)
            {
                int got = await s.ReadAsync(d, have, n - have).ConfigureAwait(false);
                if (got == 0) throw new EndOfStreamException();
                have += got;
            }
            return d;
        }

        private async Task Socks(Socket client, NetworkStream stream, Connection c)
        {
            int count = (await Exactly(stream, 1).ConfigureAwait(false))[0];
            var offered = await Exactly(stream, count).ConfigureAwait(false);
            if (!offered.Contains((byte)0))
            {
                await stream.WriteAsync(new byte[] { 5, 0xFF }, 0, 2).ConfigureAwait(false);
                return;
            }
            await stream.WriteAsync(new byte[] { 5, 0 }, 0, 2).ConfigureAwait(false);
            var head = await Exactly(stream, 4).ConfigureAwait(false);
            string host;
            if (head[3] == 1) host = new IPAddress(await Exactly(stream, 4).ConfigureAwait(false)).ToString();
            else if (head[3] == 4) host = new IPAddress(await Exactly(stream, 16).ConfigureAwait(false)).ToString();
            else if (head[3] == 3)
            {
                int n = (await Exactly(stream, 1).ConfigureAwait(false))[0];
                host = Encoding.ASCII.GetString(await Exactly(stream, n).ConfigureAwait(false));
            }
            else throw new FormatException("unknown kind of address");
            var port = await Exactly(stream, 2).ConfigureAwait(false);
            if (head[1] != 1)
            {
                // UDP and waiting for connections are not possible here
                await SocksReply(stream, 7).ConfigureAwait(false);
                return;
            }
            Set(c, host, port[0] << 8 | port[1]);
            Socket server = null;
            try { server = await Connect(c).ConfigureAwait(false); }
            catch (Exception e) { Log(c.Host + ": " + e.Message); }
            if (server == null)
            {
                c.State = Outcome.Failed;
                await SocksReply(stream, 4).ConfigureAwait(false);
                return;
            }
            await SocksReply(stream, 0).ConfigureAwait(false);
            await Tunnel(client, stream, server, c).ConfigureAwait(false);
        }

        private static Task SocksReply(Stream s, byte code)
        {
            return s.WriteAsync(new byte[] { 5, code, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10);
        }

        private void Set(Connection c, string host, int port)
        {
            c.Host = host.Trim('[', ']').ToLowerInvariant();
            c.Port = port;
            Changed(c);
        }

        private async Task Http(Socket client, NetworkStream stream, byte firstByte, Connection c)
        {
            var buffer = new byte[65536];
            buffer[0] = firstByte;
            int have = 1, end = -1;
            while (end < 0)
            {
                if (have == buffer.Length) { await Answer(stream, "431 Request Header Fields Too Large").ConfigureAwait(false); return; }
                int got = await stream.ReadAsync(buffer, have, buffer.Length - have).ConfigureAwait(false);
                if (got == 0) return;
                int from = Math.Max(0, have - 3);
                have += got;
                for (int i = from; i + 3 < have; i++)
                    if (buffer[i] == 13 && buffer[i + 1] == 10 && buffer[i + 2] == 13 && buffer[i + 3] == 10) { end = i + 4; break; }
            }
            // This encoding keeps every byte as it is
            var lines = Encoding.GetEncoding(28591).GetString(buffer, 0, end - 4).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var request = lines[0].Split(' ');
            if (request.Length != 3) { await Answer(stream, "400 Bad Request").ConfigureAwait(false); return; }
            Uri uri;
            bool connect = request[0] == "CONNECT";
            if (!Uri.TryCreate(connect ? "tcp://" + request[1] : request[1], UriKind.Absolute, out uri) || uri.Host.Length == 0 || uri.Port <= 0 || !connect && uri.Scheme != "http")
            {
                await Answer(stream, "400 Bad Request").ConfigureAwait(false);
                return;
            }
            Set(c, uri.DnsSafeHost, uri.Port);
            Socket server = null;
            try { server = await Connect(c).ConfigureAwait(false); }
            catch (Exception e) { Log(c.Host + ": " + e.Message); }
            if (server == null)
            {
                c.State = Outcome.Failed;
                await Answer(stream, "502 Bad Gateway").ConfigureAwait(false);
                return;
            }
            if (connect)
            {
                var ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection established\r\n\r\n");
                await stream.WriteAsync(ok, 0, ok.Length).ConfigureAwait(false);
                await Tunnel(client, stream, server, c, buffer.Skip(end).Take(have - end).ToArray()).ConfigureAwait(false);
                return;
            }
            try
            {
                bool applies = settings.Applies(c.Host, c.App);
                c.Direct = !applies;
                int cut;
                var head = PlainHead(lines, request, uri, applies, out cut);
                var send = head.Concat(buffer.Skip(end).Take(have - end)).ToArray();
                if (applies)
                {
                    c.Method = Method.Split;
                    await Send(server, new[] { new Piece { Data = send.Take(cut).ToArray() }, new Piece { Data = send.Skip(cut).ToArray() } }).ConfigureAwait(false);
                }
                else await Send(server, new[] { new Piece { Data = send } }).ConfigureAwait(false);
                Count(c, send.Length, 0);
                await Pump(client, stream, server, c).ConfigureAwait(false);
            }
            finally { Close(server); }
        }

        /// <summary>The request as a server wants it, and the place in the middle of the name of the site.</summary>
        public static byte[] PlainHead(string[] lines, string[] request, Uri uri, bool hide, out int cut)
        {
            var text = new StringBuilder(request[0] + " " + uri.PathAndQuery + " " + request[2] + "\r\n");
            cut = 0;
            foreach (string line in lines.Skip(1))
            {
                string name = line.Split(':')[0].Trim().ToLowerInvariant();
                if (name == "host" || name == "connection" || name == "proxy-connection" || name == "proxy-authorization" || name == "keep-alive") continue;
                text.Append(line).Append("\r\n");
            }
            text.Append(hide ? "hoSt: " : "Host: ");
            cut = text.Length + uri.Authority.Length / 2;
            // One request for each connection: the next one may be for another site
            text.Append(uri.Authority).Append("\r\nConnection: close\r\n\r\n");
            return Encoding.GetEncoding(28591).GetBytes(text.ToString());
        }

        private static Task Answer(Stream s, string status)
        {
            var d = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            return s.WriteAsync(d, 0, d.Length);
        }

        private async Task<Socket> Connect(Connection c)
        {
            var addresses = await resolver.Resolve(c.Host).ConfigureAwait(false);
            Exception last = new IOException("no address");
            foreach (var address in addresses.Take(4))
            {
                if (IPAddress.IsLoopback(address) && c.Port == Port) throw new IOException("this is the proxy itself");
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                Keep(socket);
                try
                {
                    var connecting = Task.Factory.FromAsync(socket.BeginConnect(address, c.Port, null, null), socket.EndConnect);
                    if (await Task.WhenAny(connecting, Task.Delay(5000)).ConfigureAwait(false) != connecting)
                    {
                        Forget(connecting);
                        throw new TimeoutException("no answer from " + address);
                    }
                    await connecting.ConfigureAwait(false);
                    return socket;
                }
                catch (Exception e)
                {
                    last = e;
                    Close(socket);
                }
            }
            throw last;
        }

        private async Task Tunnel(Socket client, NetworkStream stream, Socket server, Connection c, byte[] already = null)
        {
            try
            {
                var buffer = new byte[Size];
                int have = 0;
                if (already != null && already.Length > 0)
                {
                    if (already.Length > Size) throw new FormatException("too much at once");
                    Buffer.BlockCopy(already, 0, buffer, 0, already.Length);
                    have = already.Length;
                }
                Hello hello = null;
                while (true)
                {
                    HelloState state = have == 0 ? HelloState.NeedMore : Hello.Parse(buffer, have, out hello);
                    if (state != HelloState.NeedMore || have == Size) break;
                    var reading = stream.ReadAsync(buffer, have, Size - have);
                    // With some protocols the server speaks first
                    if (await Task.WhenAny(reading, Task.Delay(1000)).ConfigureAwait(false) != reading)
                    {
                        hello = null;
                        c.Direct = true;
                        if (have > 0) await Send(server, new[] { new Piece { Data = buffer.Take(have).ToArray() } }).ConfigureAwait(false);
                        await Pump(client, stream, server, c, reading, buffer, have).ConfigureAwait(false);
                        return;
                    }
                    int got = await reading.ConfigureAwait(false);
                    if (got == 0) return;
                    have += got;
                }

                if (hello == null || hello.Host == null || !settings.Applies(hello.Host, c.App))
                {
                    c.Direct = true;
                    await Send(server, new[] { new Piece { Data = buffer.Take(have).ToArray() } }).ConfigureAwait(false);
                    Count(c, have, 0);
                    await Pump(client, stream, server, c).ConfigureAwait(false);
                    return;
                }

                byte[] refusal = null;
                foreach (Method method in Candidates(hello.Host))
                {
                    c.Method = method;
                    c.Tries++;
                    Changed(c);
                    var answer = new byte[Size];
                    int got = 0;
                    string problem = "no answer";
                    try
                    {
                        if (server == null) server = await Connect(c).ConfigureAwait(false);
                        await Send(server, Methods.Build(method, buffer, have, hello)).ConfigureAwait(false);
                        var reading = new NetworkStream(server, false).ReadAsync(answer, 0, Size);
                        if (await Task.WhenAny(reading, Task.Delay(settings.PatienceMs)).ConfigureAwait(false) == reading)
                        {
                            got = await reading.ConfigureAwait(false);
                            if (got == 0) problem = "closed";
                            else if (answer[0] == 0x15)
                            {
                                // An alert: the server, or something in between, does not like it
                                problem = "refused";
                                refusal = answer.Take(got).ToArray();
                                got = 0;
                            }
                        }
                        else Forget(reading);
                    }
                    catch (IOException) { problem = "cut off"; }
                    catch (SocketException) { problem = "cut off"; }
                    if (got > 0)
                    {
                        if (c.Tries > 1) settings.Learned[hello.Host] = method;
                        await stream.WriteAsync(answer, 0, got).ConfigureAwait(false);
                        Count(c, have, got);
                        await Pump(client, stream, server, c).ConfigureAwait(false);
                        return;
                    }
                    Log(hello.Host + ": " + method + ", " + problem);
                    Close(server);
                    server = null;
                }
                Method old;
                settings.Learned.TryRemove(hello.Host, out old);
                c.State = Outcome.Blocked;
                if (refusal != null) await stream.WriteAsync(refusal, 0, refusal.Length).ConfigureAwait(false);
            }
            finally { Close(server); }
        }

        /// <summary>What has worked for this site comes first, then the others.</summary>
        public IEnumerable<Method> Candidates(string host)
        {
            if (settings.Always != null) return new[] { settings.Always.Value };
            Method known;
            if (!settings.Learned.TryGetValue(host, out known)) return Methods.Order;
            return new[] { known }.Concat(Methods.Order.Where(m => m != known));
        }

        public static async Task Send(Socket socket, IEnumerable<Piece> pieces, int pauseMs)
        {
            var stream = new NetworkStream(socket, false);
            int number = 0;
            foreach (var piece in pieces)
            {
                if (piece.Data.Length == 0) continue;
                if (number++ > 0) await Task.Delay(pauseMs).ConfigureAwait(false);
                if (piece.Lost) Hops(socket, 1);
                try { await stream.WriteAsync(piece.Data, 0, piece.Data.Length).ConfigureAwait(false); }
                finally { if (piece.Lost) Hops(socket, 128); }
            }
        }

        private Task Send(Socket socket, IEnumerable<Piece> pieces) { return Send(socket, pieces, PauseMs); }

        private static void Hops(Socket s, int count)
        {
            // 4 is IPV6_UNICAST_HOPS, which has no name in .NET
            if (s.AddressFamily == AddressFamily.InterNetworkV6) s.SetSocketOption(SocketOptionLevel.IPv6, (SocketOptionName)4, count);
            else s.Ttl = (short)count;
        }

        private void Count(Connection c, int up, int down)
        {
            Interlocked.Add(ref c.Up, up);
            Interlocked.Add(ref c.Down, down);
            Interlocked.Add(ref Up, up);
            Interlocked.Add(ref Down, down);
        }

        private async Task Pump(Socket client, NetworkStream stream, Socket server, Connection c, Task<int> pending = null, byte[] buffer = null, int offset = 0)
        {
            var far = new NetworkStream(server, false);
            var up = Copy(stream, far, server, n => Count(c, n, 0), pending, buffer, offset);
            var down = Copy(far, stream, client, n => Count(c, 0, n), null, null, 0);
            // One side may be finished while the other one still sends. An error ends both
            var first = await Task.WhenAny(up, down).ConfigureAwait(false);
            if (first.IsFaulted)
            {
                Forget(up);
                Forget(down);
                await first.ConfigureAwait(false);
            }
            if (first == down)
            {
                Forget(up);
                return;
            }
            await down.ConfigureAwait(false);
        }

        private static async Task Copy(NetworkStream from, NetworkStream to, Socket target, Action<int> count, Task<int> pending, byte[] pendingBuffer, int offset)
        {
            if (pending != null)
            {
                int got = await pending.ConfigureAwait(false);
                if (got > 0)
                {
                    await to.WriteAsync(pendingBuffer, offset, got).ConfigureAwait(false);
                    count(got);
                }
                else { Finish(target); return; }
            }
            var buffer = new byte[Size];
            while (true)
            {
                int got = await from.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (got == 0) break;
                await to.WriteAsync(buffer, 0, got).ConfigureAwait(false);
                count(got);
            }
            Finish(target);
        }

        private static void Finish(Socket s)
        {
            try { s.Shutdown(SocketShutdown.Send); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }
}
