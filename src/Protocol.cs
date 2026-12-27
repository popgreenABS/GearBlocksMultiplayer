using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GearBlocksMultiplayer
{
    /// <summary>Message identifiers. Any change to the layout of a message must bump <see cref="Protocol.Version"/>.</summary>
    internal enum Msg : byte
    {
        Hello = 1,        // client -> host
        Welcome,          // host -> client
        Reject,           // host -> client
        PlayerJoined,     // host -> clients
        PlayerLeft,       // host -> clients
        Snapshot,         // host -> client : whole scene
        HostLoading,      // host -> clients : host is changing level, wait for a new snapshot
        ClientReady,      // client -> host : scene loaded
        Rpc,              // any -> any (relayed by host)
        State,            // any -> any (relayed by host), unreliable
        Claim,            // client -> host : ownership request
        Owners,           // host -> clients : ownership changes
        Digest,           // host -> clients : structural fingerprints
        ResyncRequest,    // client -> host
        ResyncData,       // host -> client
        Variables,        // host -> clients : shared game settings
        KeyframeRequest,  // host -> clients : send full poses again
        Chat,
        Ping,
        Pong,
        Fragment,         // transport-level split of a big message
        Seat,             // any -> any (relayed by host) : somebody sat down or stood up
        Unseat,           // host -> client : this seat was already taken
        Control,          // client -> host : keys, wheels and levers
        Use,              // client -> host : a wheel or a lever is being held
        Tool,             // client -> host : grab, release or shove
        Aim,              // client -> host : where the player points while grabbing, unreliable
        Poses,            // any -> any (relayed by host) : exact poses, reliable, sent before an action which depends on them
    }

    internal static class Protocol
    {
        public const int Version = 3;
        public const uint Magic = 0x504D4247; // "GBMP"
        public const int MaxPlayers = 8;
        public const int FragmentSize = 48 * 1024;
        public const int MaxMessageFromHost = 128 * 1024 * 1024;
        public const int MaxMessageFromClient = 16 * 1024 * 1024;

        public static byte[] Pack(byte[] raw)
        {
            if (raw.Length < 512) return Prefix(0, raw, raw.Length);
            using var ms = new MemoryStream();
            ms.WriteByte(1);
            ms.Write(BitConverter.GetBytes(raw.Length), 0, 4);
            using (var ds = new DeflateStream(ms, CompressionLevel.Fastest, true)) ds.Write(raw, 0, raw.Length);
            return ms.Length < raw.Length ? ms.ToArray() : Prefix(0, raw, raw.Length);
        }

        public static byte[] Unpack(byte[] packed, int maxSize)
        {
            if (packed.Length == 0) return packed;
            if (packed[0] == 0) return packed.AsSpan(1).ToArray();
            int size = BitConverter.ToInt32(packed, 1);
            if (size < 0 || size > maxSize) throw new InvalidDataException("Bad packed size " + size);
            var raw = new byte[size];
            using var ds = new DeflateStream(new MemoryStream(packed, 5, packed.Length - 5), CompressionMode.Decompress);
            int off = 0;
            while (off < size)
            {
                int n = ds.Read(raw, off, size - off);
                if (n <= 0) throw new InvalidDataException("Truncated packed data");
                off += n;
            }
            return raw;
        }

        private static byte[] Prefix(byte b, byte[] data, int len)
        {
            var r = new byte[len + 1];
            r[0] = b;
            Buffer.BlockCopy(data, 0, r, 1, len);
            return r;
        }
    }

    internal sealed class Writer : BinaryWriter
    {
        private readonly MemoryStream _ms;
        public Writer(Msg msg) : this(new MemoryStream(128)) { Write((byte)msg); }
        private Writer(MemoryStream ms) : base(ms, Encoding.UTF8) { _ms = ms; }
        public int Length => (int)_ms.Length;
        public void Blob(byte[] data) { Write(data.Length); Write(data); }
        public byte[] Done() { Flush(); return _ms.ToArray(); }
        public void PatchUInt16(int position, ushort value)
        {
            Flush();
            long end = _ms.Position; _ms.Position = position; Write(value); Flush(); _ms.Position = end;
        }
    }

    internal sealed class Reader : BinaryReader
    {
        public Reader(byte[] data) : base(new MemoryStream(data, false), Encoding.UTF8) { }
        public int Remaining => (int)(BaseStream.Length - BaseStream.Position);
        public byte[] Blob()
        {
            int n = ReadInt32();
            if (n < 0 || n > Remaining) throw new InvalidDataException("Bad blob length " + n);
            return ReadBytes(n);
        }
        /// <summary>Epoch of a message starting with {player, epoch}, without consuming it.</summary>
        public int PeekEpoch()
        {
            long at = BaseStream.Position;
            if (Remaining < 2) return -1;
            ReadByte();
            int epoch = ReadByte();
            BaseStream.Position = at;
            return epoch;
        }

        public string ShortString(int max)
        {
            var s = ReadString();
            return s.Length > max ? s.Substring(0, max) : s;
        }
    }
}
