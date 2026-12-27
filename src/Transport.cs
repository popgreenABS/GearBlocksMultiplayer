using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace GearBlocksMultiplayer
{
    /// <summary>A remote machine, whatever the way it is connected.</summary>
    internal abstract class Link
    {
        public abstract string Description { get; }
        public abstract void Send(byte[] data, bool reliable);
        public abstract void Close();
        public object Tag;
    }

    /// <summary>All callbacks are raised from <see cref="Poll"/>, on Unity's main thread.</summary>
    internal abstract class Transport : IDisposable
    {
        public Action<Link> Connected;
        public Action<Link, string> Disconnected;
        public Action<Link, byte[]> Received;
        public abstract void Poll();
        public abstract void Dispose();
    }

    /// <summary>Direct connection by IP address. One TCP stream per peer, frames are [int length][payload].</summary>
    internal sealed class TcpTransport : Transport
    {
        private const int MaxFrame = 256 * 1024;
        private const int MaxStateBacklog = 256 * 1024;

        private readonly ConcurrentQueue<(double at, Action run)> _events = new ConcurrentQueue<(double, Action)>();
#if AUTOTEST
        /// <summary>Milliseconds added in each direction, to test as if players were far from each other.</summary>
        private static readonly double Lag = double.TryParse(Environment.GetEnvironmentVariable("GBMP_LAG"), out double ms) ? ms / 1000 : 0;
#else
        private const double Lag = 0;
#endif

        private void Post(Action a) => _events.Enqueue((Session.Now + Lag, a));
        private readonly List<TcpLink> _links = new List<TcpLink>();
        private TcpListener _listener;
        private volatile bool _disposed;

        public static TcpTransport Listen(int port, bool loopbackOnly)
        {
            var t = new TcpTransport();
            if (loopbackOnly) t._listener = new TcpListener(IPAddress.Loopback, port);
            else
            {
                t._listener = new TcpListener(IPAddress.IPv6Any, port);
                t._listener.Server.DualMode = true;
            }
            t._listener.Start();
            Start(t.AcceptLoop, "GBMP accept");
            return t;
        }

        public static TcpTransport Connect(string host, int port)
        {
            var t = new TcpTransport();
            Start(() =>
            {
                try
                {
                    var c = new TcpClient(AddressFamily.InterNetworkV6);
                    c.Client.DualMode = true;
                    if (!c.ConnectAsync(host, port).Wait(8000)) { c.Close(); throw new TimeoutException("pas de réponse"); }
                    t.Attach(c);
                }
                catch (Exception e)
                {
                    var m = (e is AggregateException a ? a.GetBaseException() : e).Message;
                    t.Post(() => t.Disconnected?.Invoke(null, m));
                }
            }, "GBMP connect");
            return t;
        }

        private static void Start(ThreadStart f, string name) => new Thread(f) { IsBackground = true, Name = name }.Start();

        private void AcceptLoop()
        {
            while (!_disposed)
            {
                try { Attach(_listener.AcceptTcpClient()); }
                catch (Exception) { if (!_disposed) Thread.Sleep(100); }
            }
        }

        private void Attach(TcpClient c)
        {
            c.NoDelay = true;
            var link = new TcpLink(this, c);
            Post(() => { _links.Add(link); Connected?.Invoke(link); });
            Start(link.ReadLoop, "GBMP read");
            Start(link.WriteLoop, "GBMP write");
        }

        public override void Poll()
        {
            while (_events.TryPeek(out var e) && e.at <= Session.Now && _events.TryDequeue(out e)) e.run();
        }

        public override void Dispose()
        {
            _disposed = true;
            try { _listener?.Stop(); } catch (Exception) { }
            foreach (var l in _links.ToArray()) l.CloseAfterFlush();
            _links.Clear();
        }

        private sealed class TcpLink : Link
        {
            private readonly TcpTransport _owner;
            private readonly TcpClient _client;
            private readonly NetworkStream _stream;
            private readonly BlockingCollection<byte[]> _out = new BlockingCollection<byte[]>();
            private readonly string _desc;
            private int _backlog;
            private int _closed;

            public TcpLink(TcpTransport owner, TcpClient client)
            {
                _owner = owner; _client = client; _stream = client.GetStream();
                _desc = client.Client.RemoteEndPoint?.ToString() ?? "?";
            }

            public override string Description => _desc;

            public override void Send(byte[] data, bool reliable)
            {
                // A late pose is useless: drop it rather than pile it up behind a slow connection.
                if (!reliable && Volatile.Read(ref _backlog) > MaxStateBacklog) return;
                Interlocked.Add(ref _backlog, data.Length);
                try { _out.Add(data); } catch (InvalidOperationException) { }
            }

            public void CloseAfterFlush()
            {
                try { _out.CompleteAdding(); } catch (ObjectDisposedException) { }
            }

            public override void Close() => Fail("connexion fermée");

            private void Fail(string why)
            {
                if (Interlocked.Exchange(ref _closed, 1) != 0) return;
                try { _out.CompleteAdding(); } catch (ObjectDisposedException) { }
                try { _client.Close(); } catch (Exception) { }
                _owner.Post(() => { _owner._links.Remove(this); _owner.Disconnected?.Invoke(this, why); });
            }

            public void WriteLoop()
            {
                try
                {
                    foreach (var d in _out.GetConsumingEnumerable())
                    {
                        _stream.Write(BitConverter.GetBytes(d.Length), 0, 4);
                        _stream.Write(d, 0, d.Length);
                        Interlocked.Add(ref _backlog, -d.Length);
                    }
                    Fail("connexion fermée");
                }
                catch (Exception e) { Fail(e.Message); }
            }

            public void ReadLoop()
            {
                try
                {
                    var head = new byte[4];
                    while (true)
                    {
                        ReadExact(head, 4);
                        int n = BitConverter.ToInt32(head, 0);
                        if (n <= 0 || n > MaxFrame) throw new InvalidDataException("trame invalide");
                        var data = new byte[n];
                        ReadExact(data, n);
                        _owner.Post(() => _owner.Received?.Invoke(this, data));
                    }
                }
                catch (Exception e) { Fail(e is EndOfStreamException ? "connexion fermée par l'autre joueur" : e.Message); }
            }

            private void ReadExact(byte[] buf, int n)
            {
                int off = 0;
                while (off < n)
                {
                    int r = _stream.Read(buf, off, n - off);
                    if (r <= 0) throw new EndOfStreamException();
                    off += r;
                }
            }
        }
    }
}
