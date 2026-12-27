using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace GearBlocksMultiplayer
{
    /// <summary>
    /// Thin binding on the steam_api64.dll already loaded and initialised by the game.
    /// Everything is polled, so it does not compete with the game's own Steam callback dispatch.
    /// </summary>
    internal static unsafe class Steam
    {
        public const uint AppId = 1305080;
        private const string Dll = "steam_api64";
        private const int FriendFlagImmediate = 4;
        private const string PresenceKey = "gbmp_host";

        [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 136)]
        public struct Identity { public int Type; public int Size; public ulong SteamId; }

        [DllImport(Dll)] private static extern IntPtr SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
        [DllImport(Dll)] private static extern IntPtr SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
        [DllImport(Dll)] private static extern IntPtr SteamAPI_SteamFriends_v017();
        [DllImport(Dll)] private static extern IntPtr SteamAPI_SteamUser_v023();
        [DllImport(Dll)] private static extern ulong SteamAPI_ISteamUser_GetSteamID(IntPtr self);
        [DllImport(Dll)] private static extern void SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(IntPtr self);
        [DllImport(Dll)] private static extern void SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref Identity id, ulong steamId);
        [DllImport(Dll)] private static extern int SteamAPI_ISteamNetworkingMessages_SendMessageToUser(IntPtr self, ref Identity to, byte* data, uint size, int flags, int channel);
        [DllImport(Dll)] private static extern int SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(IntPtr self, int channel, IntPtr* messages, int max);
        [DllImport(Dll)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(IntPtr self, ref Identity id);
        [DllImport(Dll)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(IntPtr self, ref Identity id);
        [DllImport(Dll)] private static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr msg);
        [DllImport(Dll)] private static extern int SteamAPI_ISteamFriends_GetFriendCount(IntPtr self, int flags);
        [DllImport(Dll)] private static extern ulong SteamAPI_ISteamFriends_GetFriendByIndex(IntPtr self, int i, int flags);
        [DllImport(Dll)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SteamAPI_ISteamFriends_GetFriendGamePlayed(IntPtr self, ulong id, byte* info);
        [DllImport(Dll)] private static extern IntPtr SteamAPI_ISteamFriends_GetFriendPersonaName(IntPtr self, ulong id);
        [DllImport(Dll)] private static extern IntPtr SteamAPI_ISteamFriends_GetPersonaName(IntPtr self);
        [DllImport(Dll)] private static extern IntPtr SteamAPI_ISteamFriends_GetFriendRichPresence(IntPtr self, ulong id, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
        [DllImport(Dll)] private static extern void SteamAPI_ISteamFriends_RequestFriendRichPresence(IntPtr self, ulong id);
        [DllImport(Dll)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool SteamAPI_ISteamFriends_SetRichPresence(IntPtr self, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);

        private static IntPtr _messages, _friends;
        public static bool Available { get; private set; }
        public static ulong MyId { get; private set; }
        public static string MyName { get; private set; } = "";

        public static bool Init()
        {
            if (Available) return true;
            var module = GetModuleHandleW(Dll + ".dll");
            if (module == IntPtr.Zero) return false;
            try
            {
                NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (name, _, _) => name == Dll ? module : IntPtr.Zero);
            }
            catch (InvalidOperationException) { }
            var user = SteamAPI_SteamUser_v023();
            _friends = SteamAPI_SteamFriends_v017();
            _messages = SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
            if (user == IntPtr.Zero || _friends == IntPtr.Zero || _messages == IntPtr.Zero) return false;
            MyId = SteamAPI_ISteamUser_GetSteamID(user);
            MyName = Utf8(SteamAPI_ISteamFriends_GetPersonaName(_friends));
            var utils = SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
            if (utils != IntPtr.Zero) SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(utils);
            return Available = MyId != 0;
        }

        private static string Utf8(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";

        public readonly struct Friend
        {
            public readonly ulong Id; public readonly string Name; public readonly bool Hosting;
            public Friend(ulong id, string name, bool hosting) { Id = id; Name = name; Hosting = hosting; }
        }

        /// <summary>Friends currently running GearBlocks.</summary>
        public static List<Friend> FriendsInGame(bool refreshPresence)
        {
            var r = new List<Friend>();
            if (!Available) return r;
            byte* info = stackalloc byte[32];
            int n = SteamAPI_ISteamFriends_GetFriendCount(_friends, FriendFlagImmediate);
            for (int i = 0; i < n; i++)
            {
                ulong id = SteamAPI_ISteamFriends_GetFriendByIndex(_friends, i, FriendFlagImmediate);
                if (!SteamAPI_ISteamFriends_GetFriendGamePlayed(_friends, id, info)) continue;
                if ((*(ulong*)info & 0xFFFFFF) != AppId) continue;
                if (refreshPresence) SteamAPI_ISteamFriends_RequestFriendRichPresence(_friends, id);
                bool host = Utf8(SteamAPI_ISteamFriends_GetFriendRichPresence(_friends, id, PresenceKey)) == Protocol.Version.ToString();
                r.Add(new Friend(id, Utf8(SteamAPI_ISteamFriends_GetFriendPersonaName(_friends, id)), host));
            }
            return r;
        }

        public static void Advertise(bool hosting)
        {
            if (Available) SteamAPI_ISteamFriends_SetRichPresence(_friends, PresenceKey, hosting ? Protocol.Version.ToString() : "");
        }

        private static Identity Id(ulong steamId)
        {
            var id = new Identity();
            SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref id, steamId);
            return id;
        }

        public static int Send(ulong to, byte[] data, bool reliable, int channel)
        {
            var id = Id(to);
            fixed (byte* p = data) return SteamAPI_ISteamNetworkingMessages_SendMessageToUser(_messages, ref id, p, (uint)data.Length, reliable ? 9 : 5, channel);
        }

        public static void Accept(ulong from) { var id = Id(from); SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(_messages, ref id); }
        public static void CloseSession(ulong with) { var id = Id(with); SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(_messages, ref id); }

        public static void Receive(int channel, Action<ulong, byte[]> handler)
        {
            IntPtr* msgs = stackalloc IntPtr[64];
            int n;
            do
            {
                n = SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(_messages, channel, msgs, 64);
                for (int i = 0; i < n; i++)
                {
                    // SteamNetworkingMessage_t: data ptr @0, size @8, connection @12, identity @16 (SteamID64 @24)
                    byte* m = (byte*)msgs[i];
                    var data = new byte[*(int*)(m + 8)];
                    Marshal.Copy(*(IntPtr*)m, data, 0, data.Length);
                    ulong from = *(ulong*)(m + 24);
                    SteamAPI_SteamNetworkingMessage_t_Release(msgs[i]);
                    handler(from, data);
                }
            } while (n == 64);
        }
    }

    /// <summary>Peer to peer through Steam (relayed when needed, no port to open). Only Steam friends are accepted by the host.</summary>
    internal sealed class SteamTransport : Transport
    {
        private const int Channel = 71;
        private const double Timeout = 20;
        private const int ResultOk = 1, ResultLimitExceeded = 25;

        private readonly bool _host;
        private readonly Dictionary<ulong, SteamLink> _links = new Dictionary<ulong, SteamLink>();
        private readonly HashSet<ulong> _friends = new HashSet<ulong>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _nextAccept;

        private SteamTransport(bool host) { _host = host; }

        public static SteamTransport Listen()
        {
            var t = new SteamTransport(true);
            Steam.Advertise(true);
            return t;
        }

        public static SteamTransport Connect(ulong hostId)
        {
            var t = new SteamTransport(false);
            t._friends.Add(hostId);
            t._pendingConnect = hostId;
            return t;
        }

        private ulong _pendingConnect;

        private SteamLink Add(ulong id)
        {
            var l = new SteamLink(this, id) { LastSeen = _clock.Elapsed.TotalSeconds };
            _links.Add(id, l);
            Connected?.Invoke(l);
            return l;
        }

        public override void Poll()
        {
            double now = _clock.Elapsed.TotalSeconds;
            if (_pendingConnect != 0) { var id = _pendingConnect; _pendingConnect = 0; Add(id); }

            if (_host && now >= _nextAccept)
            {
                _nextAccept = now + 1;
                _friends.Clear();
                foreach (var f in Steam.FriendsInGame(false)) { _friends.Add(f.Id); Steam.Accept(f.Id); }
            }

            Steam.Receive(Channel, (from, data) =>
            {
                if (!_links.TryGetValue(from, out var link))
                {
                    if (!_host || !_friends.Contains(from)) return;
                    link = Add(from);
                }
                link.LastSeen = now;
                if (data.Length > 0) Received?.Invoke(link, data);
            });

            foreach (var l in new List<SteamLink>(_links.Values))
            {
                l.Flush();
                if (l.Failed) Drop(l, "Steam a coupé la connexion");
                else if (now - l.LastSeen > Timeout) Drop(l, "délai dépassé");
            }
        }

        private void Drop(SteamLink l, string why)
        {
            if (!_links.Remove(l.Id)) return;
            Steam.CloseSession(l.Id);
            Disconnected?.Invoke(l, why);
        }

        public override void Dispose()
        {
            if (_host) Steam.Advertise(false);
            foreach (var l in _links.Values) { l.Flush(); }
            _links.Clear();
        }

        private sealed class SteamLink : Link
        {
            private readonly SteamTransport _owner;
            private readonly Queue<byte[]> _reliable = new Queue<byte[]>();
            public readonly ulong Id;
            public double LastSeen;
            public bool Failed;
            public SteamLink(SteamTransport owner, ulong id) { _owner = owner; Id = id; }
            public override string Description => "Steam " + Id;

            public override void Send(byte[] data, bool reliable)
            {
                if (reliable) { _reliable.Enqueue(data); Flush(); }
                else if (_reliable.Count == 0) Steam.Send(Id, data, false, Channel);
            }

            public void Flush()
            {
                while (_reliable.Count > 0)
                {
                    int r = Steam.Send(Id, _reliable.Peek(), true, Channel);
                    if (r == ResultLimitExceeded) return; // Steam's send buffer is full, try again next frame
                    _reliable.Dequeue();
                    if (r != ResultOk) { Log.Warn($"Steam send to {Id} failed: {r}"); Failed = true; return; }
                }
            }

            public override void Close() => _owner.Drop(this, "connexion fermée");
        }
    }
}
