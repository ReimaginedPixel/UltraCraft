using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Killcraft.Duels
{
    // The connection to the other player. All of it is called from the game's main thread.
    internal interface IDuelLink : IDisposable
    {
        bool Connected { get; }
        // Over for good (they left, it couldn't connect); Status says why.
        bool Closed { get; }
        string Status { get; }
        void Poll();
        // reliable: arrives, in order. Otherwise it may get lost (positions: the next one is on its way).
        void Send(byte[] data, int length, bool reliable);
        bool Receive(out byte[] data);
    }

    // Straight to an address, over TCP: two PCs on the same network (or a VPN like Hamachi or
    // Tailscale), or two copies of the game on one PC to try things out. One guest at a time.
    internal sealed class TcpDuelLink : IDuelLink
    {
        public const int DefaultPort = 27517;
        private const int MaxFrame = 4096;

        private readonly ConcurrentQueue<byte[]> incoming = new ConcurrentQueue<byte[]>();
        private readonly BlockingCollection<byte[]> outgoing = new BlockingCollection<byte[]>(1024);
        private TcpListener listener;
        private volatile TcpClient client;
        private volatile bool connected, closed;
        private volatile string status;

        public bool Connected => connected && !closed;
        public bool Closed => closed;
        public string Status => status;

        public static TcpDuelLink Host(int port)
        {
            var link = new TcpDuelLink { status = $"Waiting for your friend on port {port}" };
            link.listener = new TcpListener(IPAddress.Any, port);
            link.listener.Start(1);
            link.Background("duel host", () =>
            {
                TcpClient c = link.listener.AcceptTcpClient();
                link.listener.Stop();  // (one guest)
                link.Run(c);
            });
            return link;
        }

        public static TcpDuelLink Join(string address)
        {
            ParseAddress(address, out string host, out int port);
            var link = new TcpDuelLink { status = $"Connecting to {host}:{port}" };
            link.Background("duel guest", () =>
            {
                var c = new TcpClient();
                link.client = c;  // (so Dispose can end a connection still being made)
                c.Connect(host, port);
                link.Run(c);
            });
            return link;
        }

        public static void ParseAddress(string address, out string host, out int port)
        {
            host = (address ?? "").Trim();
            port = DefaultPort;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && host.IndexOf(':') == colon && int.TryParse(host.Substring(colon + 1), out int p) && p > 0 && p < 65536)
            {
                port = p;
                host = host.Substring(0, colon);
            }
            if (host.Length == 0)
            {
                host = "127.0.0.1";
            }
        }

        private void Background(string name, Action work)
        {
            new Thread(() =>
            {
                try
                {
                    work();
                }
                catch (Exception e)
                {
                    End(connected ? "The connection was lost" : e is SocketException ? "Couldn't connect" : e.Message);
                }
            }) { IsBackground = true, Name = name }.Start();
        }

        private void Run(TcpClient c)
        {
            client = c;
            if (closed)
            {
                c.Close();
                return;
            }
            c.NoDelay = true;
            NetworkStream stream = c.GetStream();
            status = "Connected";
            connected = true;
            Background("duel send", () =>
            {
                foreach (byte[] frame in outgoing.GetConsumingEnumerable())
                {
                    stream.Write(frame, 0, frame.Length);
                }
            });
            var head = new byte[2];
            while (!closed)
            {
                ReadAll(stream, head, 2);
                int n = head[0] | (head[1] << 8);
                if (n == 0 || n > MaxFrame)
                {
                    throw new InvalidOperationException("The other side sent something that isn't a duel");
                }
                var data = new byte[n];
                ReadAll(stream, data, n);
                incoming.Enqueue(data);
            }
        }

        private static void ReadAll(NetworkStream stream, byte[] into, int n)
        {
            for (int at = 0; at < n;)
            {
                int got = stream.Read(into, at, n - at);
                if (got <= 0)
                {
                    throw new SocketException((int)SocketError.ConnectionReset);
                }
                at += got;
            }
        }

        public void Poll()
        {
        }

        public void Send(byte[] data, int length, bool reliable)
        {
            if (!Connected || length <= 0 || length > MaxFrame)
            {
                return;
            }
            var frame = new byte[length + 2];
            frame[0] = (byte)length;
            frame[1] = (byte)(length >> 8);
            Array.Copy(data, 0, frame, 2, length);
            // (A connection that stopped taking anything: positions are skipped, and if it's full of
            // things that matter it's gone.)
            if (!outgoing.TryAdd(frame) && reliable)
            {
                End("The connection was lost");
            }
        }

        public bool Receive(out byte[] data) => incoming.TryDequeue(out data);

        private void End(string why)
        {
            if (closed)
            {
                return;
            }
            status = why;
            closed = true;
            outgoing.CompleteAdding();
            try
            {
                listener?.Stop();
                client?.Close();
            }
            catch (Exception)
            {
                // (already gone)
            }
        }

        public void Dispose()
        {
            // (What was just said, a goodbye, gets a moment to leave.)
            for (int i = 0; i < 20 && Connected && outgoing.Count > 0; i++)
            {
                Thread.Sleep(5);
            }
            End("Left the duel");
        }
    }
}
