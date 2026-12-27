using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.Variables;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    internal sealed class Peer
    {
        public byte Id = World.NoPlayer;
        public string Name = "?";
        public Link Link;         // null for players reached through the host
        public bool Synced;       // has received a snapshot: must get every action from now on
        public bool Ready;        // has finished loading it
        public double Ping;
        public double ConnectedAt;
        public MemoryStream Partial;
        // Remote clock, estimated from the fastest messages
        public double ClockOffset = double.MinValue;
        public bool Authenticated => Id != World.NoPlayer;
    }

    /// <summary>A multiplayer game, seen from this machine. The host relays everything between the guests.</summary>
    internal sealed class Session
    {
        private const float HoldSeconds = 1.5f; // a selection keeps a frozen construction for its builder this long after the last claim
        private const int UnreliableSize = 1100;
        private const double DigestPeriod = 3, RefreshPeriod = 2;
        private const int IdBlock = 7000;

        public static Session Current { get; private set; }
        public static readonly List<string> Messages = new List<string>();
        public static string Status = "";
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static double Now => Clock.Elapsed.TotalSeconds;

        public readonly bool IsHost;
        public readonly World World = new World();
        public readonly RpcBridge Rpc;
        public readonly Players Players;
        public readonly List<Peer> Peers = new List<Peer>();
        public byte MyId;
        public byte Epoch;
        public bool SceneReady;
        public long BytesOut;
        public int Repairs, StatesIn, SamplesIn, SamplesRefused;

        private readonly List<Transport> _transports = new List<Transport>();
        private readonly HashSet<IntPtr> _held = new HashSet<IntPtr>();
        private readonly Dictionary<ushort, (byte player, double until)> _holds = new Dictionary<ushort, (byte, double)>();
        private readonly Dictionary<ushort, double> _claimed = new Dictionary<ushort, double>();
        private readonly Dictionary<ushort, double> _refused = new Dictionary<ushort, double>();
        private readonly Queue<(byte sender, Reader reader)> _waiting = new Queue<(byte, Reader)>();
        private readonly Dictionary<ushort, uint> _suspects = new Dictionary<ushort, uint>();
        private readonly Dictionary<string, byte[]> _sentVariables = new Dictionary<string, byte[]>();
        private List<VariableAssetBase> _variables;
        private Dictionary<ushort, (byte editor, byte user)> _snapshotOwners;
        private ushort _baseConstruction, _basePart;
        private bool _halfTick;
        private bool _loadingSnapshot;
        private Reader _nextSnapshot; // received while the previous one was still loading
        private readonly string _password;
        private double _nextState, _nextProbe, _nextSecond, _nextDigest;

        private Session(bool host, string password) { IsHost = host; _password = password ?? ""; Rpc = new RpcBridge(this); Players = new Players(this); }

        private Peer Host => Peers.FirstOrDefault(p => p.Id == 0);

        // ------------------------------------------------------------------ start / stop

        public static bool StartHost(bool steam, bool ip, int port, string password, bool loopbackOnly = false)
        {
            Stop(null);
            if (!Game.InScene) { Notify("Charge ou crée d'abord une partie, puis héberge-la."); return false; }
            if (Game.LocalPlayerId != 0) { Notify("Recharge d'abord une de tes parties pour pouvoir héberger."); return false; }
            var s = new Session(true, password);
            try
            {
                if (ip) s.Use(TcpTransport.Listen(port, loopbackOnly));
                if (steam && Steam.Init()) s.Use(SteamTransport.Listen());
            }
            catch (Exception e)
            {
                foreach (var t in s._transports) t.Dispose();
                Notify("Impossible d'ouvrir le port " + port + " : " + e.Message);
                return false;
            }
            if (s._transports.Count == 0) { Notify("Steam n'est pas disponible : active la connexion par IP."); return false; }
            s.SceneReady = true;
            s.World.Rescan(0);
            Current = s;
            Notify("Partie ouverte aux autres joueurs.");
            return true;
        }

        public static void JoinIp(string address, int port, string password) => Join(TcpTransport.Connect(address, port), password, address);

        public static void JoinSteam(ulong id, string name, string password)
        {
            if (Steam.Init()) Join(SteamTransport.Connect(id), password, name);
        }

        private static void Join(Transport t, string password, string where)
        {
            if (Game.LocalPlayerId != World.NoPlayer && !Game.InScene) { t.Dispose(); Notify("Attends la fin du chargement avant de rejoindre une partie."); return; }
            Stop(null);
            var s = new Session(false, password) { MyId = World.NoPlayer };
            s.Use(t);
            Current = s;
            Notify("Connexion à " + where + "...");
        }

        private void Use(Transport t)
        {
            t.Connected = OnConnected;
            t.Disconnected = OnDisconnected;
            t.Received = OnReceived;
            _transports.Add(t);
        }

        public static void Stop(string reason)
        {
            var s = Current;
            if (s == null) return;
            Current = null;
            foreach (var t in s._transports) try { t.Dispose(); } catch (Exception e) { Log.Exception("Dispose", e); }
            if (s.SceneReady && Game.InScene)
            {
                try
                {
                    // The scene goes on alone: remove the other characters and simulate everything here.
                    foreach (var p in s.Peers) s.RemoveCharacter(p.Id);
                    s.World.TakeOver();
                    s.Players.GiveBack();
                }
                catch (Exception e) { Log.Exception("Stop", e); }
            }
            if (reason != null) Notify("Multijoueur arrêté : " + reason);
        }

        /// <summary>Called when a level is loaded outside any session.</summary>
        public static void OnBroadcastWithoutSession(uint handle)
        {
            var loader = Game.Loader;
            if (loader == null || (handle != loader.newSceneMethod && handle != loader.loadSceneMethod)) return;
            // A former guest still has the number the host gave them; single player expects 0.
            if (Game.LocalPlayerId != World.NoPlayer && Game.LocalPlayerId != 0) Game.LocalPlayerId = 0;
        }

        public static void Notify(string s)
        {
            Status = s;
            AddMessage(s);
        }

        private static void AddMessage(string s)
        {
            Log.Info(s);
            Messages.Add(s);
            if (Messages.Count > 60) Messages.RemoveAt(0);
            Overlay.LastMessageAt = Now;
        }

        // ------------------------------------------------------------------ sending

        public void SendTo(Peer p, byte[] raw, bool reliable = true)
        {
            if (p.Link == null) return;
            if (!reliable) { p.Link.Send(raw, false); BytesOut += raw.Length; return; }
            var data = Protocol.Pack(raw);
            for (int off = 0; off < data.Length;)
            {
                int n = Math.Min(Protocol.FragmentSize, data.Length - off);
                var f = new byte[n + 2];
                f[0] = (byte)Msg.Fragment;
                f[1] = (byte)(off + n == data.Length ? 1 : 0);
                Buffer.BlockCopy(data, off, f, 2, n);
                p.Link.Send(f, true);
                BytesOut += f.Length;
                off += n;
            }
        }

        /// <summary>To everybody who has the scene (guests only have the host as a direct peer).</summary>
        public void SendToSynced(byte[] raw, Peer except)
        {
            foreach (var p in Peers) if (p != except && p.Synced) SendTo(p, raw);
        }

        public void SendUnreliable(byte[] raw, Peer except)
        {
            foreach (var p in Peers) if (p != except && p.Ready) SendTo(p, raw, false);
        }

        // ------------------------------------------------------------------ connections

        private void OnConnected(Link link)
        {
            var p = new Peer { Link = link, ConnectedAt = Now };
            link.Tag = p;
            Peers.Add(p);
            if (IsHost) return;
            p.Id = 0;
            var w = new Writer(Msg.Hello);
            w.Write(Protocol.Magic); w.Write(Protocol.Version); w.Write(Application.version);
            w.Write(PlayerName()); w.Write(_password);
            SendTo(p, w.Done());
        }

        private static string PlayerName()
        {
#if AUTOTEST
            string test = Environment.GetEnvironmentVariable("GBMP_NAME");
            if (!string.IsNullOrEmpty(test)) return test;
#endif
            if (Steam.Init() && Steam.MyName != "") return Steam.MyName;
            return Game.Connect?.playerNameVar?.Value ?? "Joueur";
        }

        private void OnDisconnected(Link link, string why)
        {
            if (!IsHost)
            {
                Stop(link == null ? "connexion impossible (" + why + ")" : why);
                return;
            }
            if (link?.Tag is Peer p) Leave(p, why);
        }

        private void Leave(Peer p, string why)
        {
            if (!Peers.Remove(p) || !p.Authenticated) return;
            AddMessage(p.Name + " a quitté la partie (" + why + ")");
            var w = new Writer(Msg.PlayerLeft);
            w.Write(p.Id);
            foreach (var o in Peers) if (o.Authenticated) SendTo(o, w.Done());
            ForgetPlayer(p.Id);
        }

        private void ForgetPlayer(byte id)
        {
            foreach (var h in _holds.Where(h => h.Value.player == id).Select(h => h.Key).ToArray()) _holds.Remove(h);
            if (!SceneReady) return;
            RemoveCharacter(id);
            Players.Forget(id);
            foreach (var t in World.Tracks.Values) if (t.Editor == id) World.SetEditor(t, 0);
        }

        private void RemoveCharacter(byte id)
        {
            foreach (var t in World.Tracks.Values.ToArray())
                if (t.Construction.CharacterPlayerID == id)
                {
                    if (id != MyId) World.SetColliders(t, true); // the game may use these objects again
                    Game.Destroy(t.Construction);
                }
            World.Rescan(MyId);
        }

        // ------------------------------------------------------------------ receiving

        private void OnReceived(Link link, byte[] data)
        {
            var p = link.Tag as Peer;
            if (p == null || data.Length == 0) return;
            try
            {
                if (data[0] != (byte)Msg.Fragment)
                {
                    if (!p.Authenticated) return;
                    if ((Msg)data[0] == Msg.State) OnState(p, data, false);
                    else if ((Msg)data[0] == Msg.Aim && IsHost && SceneReady && data.Length > 1 && data[1] == Epoch)
                    {
                        var aim = new Reader(data);
                        aim.ReadUInt16();
                        Players.OnAim(p, aim);
                    }
                    return;
                }
                int max = !IsHost ? Protocol.MaxMessageFromHost : p.Authenticated ? Protocol.MaxMessageFromClient : 4096;
                p.Partial ??= new MemoryStream();
                p.Partial.Write(data, 2, data.Length - 2);
                if (p.Partial.Length > max) throw new InvalidDataException("message trop gros");
                if (data[1] == 0) return;
                var whole = p.Partial.ToArray();
                p.Partial = null;
                Handle(p, new Reader(Protocol.Unpack(whole, max)));
            }
            catch (Exception e)
            {
                Log.Exception("Message de " + p.Name, e);
                if (e is InvalidDataException) link.Close();
            }
        }

        private void Handle(Peer p, Reader r)
        {
            var msg = (Msg)r.ReadByte();
            if (IsHost)
            {
                if (msg == Msg.Hello) { OnHello(p, r); return; }
                if (!p.Authenticated) throw new InvalidDataException("message avant authentification");
            }
            switch (msg)
            {
                case Msg.Ping: { var w = new Writer(Msg.Pong); w.Write(r.ReadDouble()); SendTo(p, w.Done()); break; }
                case Msg.Pong:
                {
                    double ping = (Now - r.ReadDouble()) * 1000;
                    p.Ping = p.Ping == 0 || ping < p.Ping ? ping : p.Ping + (ping - p.Ping) * 0.2; // mostly the fastest ones: the others waited somewhere
                    break;
                }
                case Msg.Chat: OnChat(p, r); break;
                case Msg.Rpc: OnRpc(p, r); break;
                case Msg.Poses when IsHost: OnState(p, Raw(r), true); break;
                case Msg.Seat when IsHost:
                    if (SceneReady && p.Synced && r.PeekEpoch() == Epoch) Players.OnSeat(p, r);
                    break;
                default:
                    if (IsHost) HandleOnHost(p, msg, r); else HandleOnGuest(p, msg, r);
                    break;
            }
        }

        private void HandleOnHost(Peer p, Msg msg, Reader r)
        {
            if (r.ReadByte() != Epoch) return; // about a level we already left
            switch (msg)
            {
                case Msg.ClientReady:
                    p.Ready = true;
                    AddMessage(p.Name + " est arrivé !");
                    SendOwners(World.Tracks.Values, p);
                    Players.SendSeats(p);
                    foreach (var o in Peers) if (o != p && o.Ready) SendTo(o, new Writer(Msg.KeyframeRequest).Done());
                    ForceKeyframe();
                    break;
                case Msg.Claim:
                {
                    bool hold = r.ReadBoolean();
                    for (int n = r.ReadUInt16(); n > 0; n--) Grant(p.Id, r.ReadUInt16(), hold);
                    break;
                }
                case Msg.ResyncRequest: OnResyncRequest(p, r); break;
                case Msg.Control: if (SceneReady) Players.OnControls(p, r); break;
                case Msg.Use: if (SceneReady) Players.OnUse(p, r); break;
                case Msg.Tool: if (SceneReady) Players.OnTool(p, r); break;
            }
        }

        private void HandleOnGuest(Peer p, Msg msg, Reader r)
        {
            switch (msg)
            {
                case Msg.Reject: Stop(r.ShortString(200)); break;
                case Msg.Welcome:
                {
                    MyId = r.ReadByte();
                    World.Me = MyId;
                    p.Name = r.ShortString(40);
                    for (int n = r.ReadByte(); n > 0; n--) Peers.Add(new Peer { Id = r.ReadByte(), Name = r.ShortString(40) });
                    Notify("Connecté à la partie de " + p.Name + ", réception de la scène...");
                    break;
                }
                case Msg.PlayerJoined:
                {
                    var n = new Peer { Id = r.ReadByte(), Name = r.ShortString(40) };
                    Peers.Add(n);
                    AddMessage(n.Name + " rejoint la partie.");
                    break;
                }
                case Msg.PlayerLeft:
                {
                    byte id = r.ReadByte();
                    var gone = Peers.FirstOrDefault(o => o.Id == id);
                    if (gone == null) break;
                    Peers.Remove(gone);
                    AddMessage(gone.Name + " a quitté la partie.");
                    ForgetPlayer(id);
                    break;
                }
                case Msg.HostLoading:
                    p.Synced = p.Ready = false;
                    SceneReady = false;
                    _waiting.Clear();
                    Notify("L'hôte change de niveau...");
                    break;
                case Msg.Snapshot:
                    _waiting.Clear(); // what came before is already part of it, what comes next must be kept
                    if (_loadingSnapshot) _nextSnapshot = r; else OnSnapshot(p, r);
                    break;
                default:
                    if (!SceneReady) { r.BaseStream.Position = 0; _waiting.Enqueue((0, r)); break; }
                    HandleInScene(msg, r);
                    break;
            }
        }

        private static byte[] Raw(Reader r) => ((MemoryStream)r.BaseStream).ToArray();

        private void HandleInScene(Msg msg, Reader r)
        {
            switch (msg)
            {
                case Msg.Owners:
                    for (int n = r.ReadUInt16(); n > 0; n--)
                    {
                        ushort id = r.ReadUInt16(); byte editor = r.ReadByte();
                        var t = World.Find(id);
                        if (t == null) continue;
                        if (editor != MyId) _refused[id] = Now + HoldSeconds;
                        World.SetEditor(t, editor);
                    }
                    break;
                case Msg.Digest: OnDigest(r); break;
                case Msg.Poses: OnState(Host, Raw(r), true); break;
                case Msg.Seat: Players.OnSeat(null, r); break;
                case Msg.Unseat:
                    Players.LeaveSeat();
                    Notify("Cette place est déjà prise.");
                    break;
                case Msg.ResyncData: OnResyncData(r); break;
                case Msg.Variables: OnVariables(r); break;
                case Msg.KeyframeRequest: ForceKeyframe(); break;
            }
        }

        // ------------------------------------------------------------------ joining

        private void OnHello(Peer p, Reader r)
        {
            string refusal = null;
            if (p.Authenticated) return;
            if (r.ReadUInt32() != Protocol.Magic) throw new InvalidDataException("protocole inconnu");
            int version = r.ReadInt32();
            string game = r.ShortString(40), name = r.ShortString(32), password = r.ShortString(64);
            if (version != Protocol.Version) refusal = "versions du mod différentes (hôte " + Protocol.Version + ", toi " + version + ")";
            else if (game != Application.version) refusal = "versions de GearBlocks différentes (hôte " + Application.version + ", toi " + game + ")";
            else if (password != _password) refusal = "mot de passe incorrect";
            byte id = 1;
            while (Peers.Any(o => o.Id == id)) id++;
            if (refusal == null && id >= Protocol.MaxPlayers) refusal = "partie complète";
            if (refusal != null)
            {
                var w = new Writer(Msg.Reject); w.Write(refusal); SendTo(p, w.Done());
                AddMessage("Connexion refusée à " + name + " : " + refusal);
                return;
            }

            var welcome = new Writer(Msg.Welcome);
            welcome.Write(id); welcome.Write(PlayerName());
            var others = Peers.Where(o => o.Authenticated).ToArray();
            welcome.Write((byte)others.Length);
            foreach (var o in others) { welcome.Write(o.Id); welcome.Write(o.Name); }
            SendTo(p, welcome.Done());

            p.Id = id; p.Name = name == "" ? "Joueur " + id : name;
            var joined = new Writer(Msg.PlayerJoined); joined.Write(id); joined.Write(p.Name);
            foreach (var o in others) SendTo(o, joined.Done());
            AddMessage(p.Name + " rejoint la partie...");
            if (SceneReady) SendSnapshot(p);
        }

        private void SendSnapshot(Peer p)
        {
            World.Rescan(0);
            var scene = Game.SaveScene();
            var w = new Writer(Msg.Snapshot);
            w.Write(Epoch);
            // Each player numbers what they create from a different start, so that simultaneous actions do not collide.
            w.Write((ushort)((Game.LastConstructionId + p.Id * IdBlock) % 65000));
            w.Write((ushort)((Game.LastPartId + p.Id * IdBlock) % 65000));
            w.Write((ushort)World.Tracks.Count);
            foreach (var t in World.Tracks.Values) { w.Write(t.Id); w.Write(t.Editor); w.Write(t.User); }
            w.Blob(scene);
            SendTo(p, w.Done());
            p.Synced = true; p.Ready = false;
            Log.Info($"Snapshot for {p.Name}: {scene.Length} bytes, {World.Tracks.Count} constructions");
            _sentVariables.Clear();
        }

        private void OnSnapshot(Peer host, Reader r)
        {
            Epoch = r.ReadByte();
            _baseConstruction = r.ReadUInt16(); _basePart = r.ReadUInt16();
            _snapshotOwners = new Dictionary<ushort, (byte, byte)>();
            for (int n = r.ReadUInt16(); n > 0; n--) { ushort id = r.ReadUInt16(); _snapshotOwners[id] = (r.ReadByte(), r.ReadByte()); }
            var scene = r.Blob();
            SceneReady = false;
            _suspects.Clear(); _claimed.Clear(); _refused.Clear();
            World.Clear(); Players.Clear();
            foreach (var p in Peers) p.ClockOffset = double.MinValue;
            Notify("Chargement de la scène...");
            _loadingSnapshot = true;
            if (!Game.LoadScene(scene, MyId)) { Stop("scène de l'hôte illisible"); return; }
            host.Synced = true;
        }

        /// <summary>A level is being loaded on this machine at the request of the local player (or of the game).</summary>
        public void OnLocalLevelChange()
        {
            if (!IsHost)
            {
                Stop("tu as chargé une autre partie");
                Game.LocalPlayerId = 0;
                return;
            }
            SceneReady = false;
            Epoch++;
            World.Clear(); _holds.Clear(); Players.Clear();
            foreach (var p in Peers) { p.Synced = p.Ready = false; if (p.Authenticated) SendTo(p, new Writer(Msg.HostLoading).Done()); }
        }

        /// <summary>The scene is loaded; the game is about to spawn the local character.</summary>
        public void OnSceneLoading()
        {
            // A level nobody announced, for instance one which was already loading when the session was opened.
            if (IsHost && SceneReady) OnLocalLevelChange();
            if (IsHost || !_loadingSnapshot) return;
            Game.LastConstructionId = _baseConstruction;
            Game.LastPartId = _basePart;
            World.Rescan(0);
            foreach (var t in World.Tracks.Values)
            {
                if (_snapshotOwners.TryGetValue(t.Id, out var who)) { t.Editor = who.editor; t.User = who.user; }
                t.Dirty = true;
            }
        }

        public void OnSceneReady()
        {
            _variables = null;
            if (IsHost)
            {
                SceneReady = true;
                World.Rescan(0);
                foreach (var p in Peers) if (p.Authenticated) SendSnapshot(p);
                return;
            }
            if (!_loadingSnapshot) return;
            _loadingSnapshot = false;
            if (_nextSnapshot != null) return; // outdated already, see Update
            SceneReady = true;
            World.Rescan(MyId);
            var host = Host;
            if (host == null) return;
            host.Ready = true;
            // The saved position is the host's: do not start inside them.
            var me = Game.LocalPlayer;
            if (me != null) { var pos = me.transform.position; me.transform.position = new Vector3(pos.x + 1.5f * MyId, pos.y + 0.3f, pos.z); }
            var w = new Writer(Msg.ClientReady); w.Write(Epoch);
            SendTo(host, w.Done());
            ForceKeyframe();
            Notify("En jeu avec " + host.Name + " !");
            Overlay.Close(); // opened in the main menu, it would keep the keys of the game disabled
        }

        // ------------------------------------------------------------------ actions

        private void OnRpc(Peer p, Reader r)
        {
            byte sender = r.ReadByte();
            byte epoch = r.ReadByte();
            if (IsHost)
            {
                if (epoch != Epoch || !p.Synced || !SceneReady) return;
                sender = p.Id;
            }
            else if (!SceneReady) { r.BaseStream.Position = 0; _waiting.Enqueue((sender, r)); return; }
            Rpc.Apply(sender, r);
            if (!IsHost) return;
            var raw = Raw(r);
            raw[1] = p.Id;
            SendToSynced(raw, p);
        }

        private void OnChat(Peer p, Reader r)
        {
            string name = r.ShortString(40), text = r.ShortString(300);
            if (IsHost)
            {
                name = p.Name;
                foreach (var o in Peers) if (o != p && o.Authenticated) SendTo(o, ChatMessage(name, text));
            }
            AddMessage(name + " : " + text);
        }

        private static byte[] ChatMessage(string name, string text)
        {
            var w = new Writer(Msg.Chat); w.Write(name); w.Write(text); return w.Done();
        }

        public void Chat(string text)
        {
            string name = PlayerName();
            foreach (var p in Peers) if (p.Link != null && p.Authenticated) SendTo(p, ChatMessage(name, text));
            AddMessage(name + " : " + text);
        }

        // ------------------------------------------------------------------ who simulates, who builds

        public bool OwnsForRpc(Construction c)
        {
            var t = World.Find(c);
            return t == null || t.Owner == MyId;
        }

        /// <summary>The last player to use something controls it when nobody sits in it.</summary>
        public void SetUser(Construction c, byte player)
        {
            var t = World.Find(c);
            if (t == null || t.User == player) return;
            t.User = player;
            Players.AssignControls();
        }

        private void Claim(List<ushort> ids, bool hold)
        {
            if (IsHost) { foreach (var id in ids) Grant(0, id, hold); return; }
            var w = new Writer(Msg.Claim);
            w.Write(Epoch); w.Write(hold); w.Write((ushort)ids.Count);
            foreach (var id in ids) w.Write(id);
            SendTo(Host, w.Done());
            // Start at once: the host only refuses when somebody else is building it, and says so.
            foreach (var id in ids)
            {
                var t = World.Find(id);
                if (hold && t != null && t.Frozen && !(_refused.TryGetValue(id, out double until) && Now < until)) World.SetEditor(t, MyId);
            }
        }

        /// <summary>Host only: lets a player move a frozen construction, unless somebody else is building it.</summary>
        private void Grant(byte player, ushort id, bool hold)
        {
            var t = World.Find(id);
            if (t == null) return;
            World.Refresh(t);
            if (t.IsCharacter || !t.Frozen) return;
            if (_holds.TryGetValue(id, out var h) && h.player != player && Now < h.until)
            {
                var refused = Peers.FirstOrDefault(p => p.Id == player);
                if (refused != null) SendOwners(new[] { t }, refused);
                return;
            }
            if (hold) _holds[id] = (player, Now + HoldSeconds);
            if (t.Editor == player) return;
            World.SetEditor(t, player);
            SendOwners(new[] { t }, null);
        }

        private void SendOwners(IEnumerable<ConstructionTrack> tracks, Peer only)
        {
            var list = tracks.ToArray();
            var w = new Writer(Msg.Owners);
            w.Write((ushort)list.Length);
            foreach (var t in list) { w.Write(t.Id); w.Write(t.Editor); }
            if (only != null) SendTo(only, w.Done()); else SendToSynced(w.Done(), null);
        }

        private void ProbeLocalPlayer()
        {
            Players.Update(_held);
            if (_held.Count == 0) return;
            var ids = new List<ushort>();
            foreach (var ptr in _held)
            {
                var t = World.Find(new Construction(ptr));
                if (t == null || t.IsCharacter) continue;
                if (t.Editor == MyId && _claimed.TryGetValue(t.Id, out double next) && Now < next) continue; // renew the hold from time to time
                _claimed[t.Id] = Now + HoldSeconds / 3;
                ids.Add(t.Id);
            }
            if (ids.Count > 0) Claim(ids, true);
        }

        // ------------------------------------------------------------------ poses

        private void ForceKeyframe()
        {
            foreach (var t in World.Tracks.Values) t.ForceSend = true;
        }

        private Writer BeginState(Msg type)
        {
            var w = new Writer(type);
            w.Write(MyId); w.Write(Epoch); w.Write((uint)(long)(Now * 1000));
            return w;
        }

        /// <summary>
        /// An attachment keeps the parts as they are at that moment. The others must have them at the same place before replaying it,
        /// and not where they were a moment ago.
        /// </summary>
        public void SendExactPoses()
        {
            if (!SceneReady || !Peers.Any(p => p.Synced)) return;
            SendPoses(true);
        }

        private bool HasMoved(ConstructionTrack t)
        {
            if (t.Moved) return true;
            foreach (var c in t.Composites) if (!Pose3.Near(c.Sent, c.Current.Transform(c.KeyLocal), 0.0004f, 1e-7f)) return true;
            return false;
        }

        private void SendPoses(bool exact)
        {
            if (!exact && !Peers.Any(p => p.Ready)) return;
            double now = Now;
            Writer w = null;
            ushort seat = World.NoPart;
            Pose3 seatPose = default;
            if (Players.Seat != null)
            {
                seat = Players.Seat.ID;
                Players.Seat.transform.GetPositionAndRotation(out var sp, out var sr);
                seatPose = new Pose3(sp, sr);
            }

            foreach (var t in World.Tracks.Values)
            {
                World.Refresh(t);
                if (t.Owner != MyId) continue;
                if (!exact && !t.Followed && _halfTick) continue;
                if (exact && (t.IsCharacter || !t.Frozen || !HasMoved(t))) continue;
                ushort reference = t.IsCharacter ? seat : World.NoPart;
                bool force = t.ForceSend || exact || t.Followed;
                t.ForceSend = false;
                if (exact) t.Moved = false;
                int countAt = -1; ushort count = 0; Vector3 origin = default;

                foreach (var c in t.Composites)
                {
                    var pose = c.Current.Transform(c.KeyLocal);
                    if (reference != World.NoPart) pose = seatPose.Relative(pose);
                    if (!Quantize.IsFinite(pose.P)) continue;
                    bool refresh = now - c.SentAt > RefreshPeriod;
                    if (!force && !refresh && c.SentRef == reference && Pose3.Near(c.Sent, pose, 0.0004f, 1e-7f)) continue;
                    if (!exact && !refresh) t.Moved = true;
                    c.Sent = pose; c.SentRef = reference; c.SentAt = now;

                    var d = Pose3.Sub(pose.P, origin);
                    bool fits = countAt >= 0 && Math.Abs(d.x) < Quantize.PositionRange && Math.Abs(d.y) < Quantize.PositionRange && Math.Abs(d.z) < Quantize.PositionRange;
                    if (!exact && w != null && w.Length > UnreliableSize) { if (countAt >= 0) w.PatchUInt16(countAt, count); SendUnreliable(w.Done(), null); w = null; fits = false; countAt = -1; }
                    if (!fits)
                    {
                        if (countAt >= 0) w.PatchUInt16(countAt, count);
                        w ??= BeginState(exact ? Msg.Poses : Msg.State);
                        w.Write(t.Id); w.Write(reference); w.Write(t.Followed);
                        countAt = w.Length; count = 0;
                        w.Write((ushort)0);
                        origin = pose.P; d = default;
                        Quantize.WriteVector(w, origin);
                    }
                    w.Write(c.Key);
                    w.Write((short)Math.Round(d.x / Quantize.PositionStep));
                    w.Write((short)Math.Round(d.y / Quantize.PositionStep));
                    w.Write((short)Math.Round(d.z / Quantize.PositionStep));
                    Quantize.WriteRotation(w, pose.R);
                    if (t.Followed)
                    {
                        Quantize.WriteSmallVector(w, c.Body.linearVelocity);
                        Quantize.WriteSmallVector(w, c.Body.angularVelocity);
                    }
                    count++;
                }
                if (countAt >= 0) w.PatchUInt16(countAt, count);
            }
            if (w == null) return;
            if (exact) SendToSynced(w.Done(), null); else SendUnreliable(w.Done(), null);
        }

        private void OnState(Peer p, byte[] data, bool exact)
        {
            if (!SceneReady) return;
            var r = new Reader(data);
            r.ReadByte();
            byte sender = r.ReadByte();
            if (r.ReadByte() != Epoch) return;
            if (IsHost)
            {
                sender = p.Id;
                data[1] = p.Id;
                if (exact) SendToSynced(data, p); else SendUnreliable(data, p);
            }
            var from = IsHost ? p : Peers.FirstOrDefault(o => o.Id == sender);
            if (from == null) return;
            StatesIn++;
            double time = r.ReadUInt32() / 1000.0;
            double offset = time - Now;
            if (offset > from.ClockOffset || from.ClockOffset - offset > 2) from.ClockOffset = offset;
            else from.ClockOffset += (offset - from.ClockOffset) * 0.005;

            double interval = 1.0 / Plugin.SendRate.Value;
            while (r.Remaining > 0)
            {
                var t = World.Find(r.ReadUInt16());
                ushort reference = r.ReadUInt16();
                bool followed = r.ReadBoolean();
                int n = r.ReadUInt16();
                var origin = Quantize.ReadVector(r);
                bool accept = t != null && t.Owner == sender && sender != MyId;
                if (accept) World.Refresh(t);
                for (; n > 0; n--)
                {
                    ushort key = r.ReadUInt16();
                    var d = new Vector3(r.ReadInt16() * Quantize.PositionStep, r.ReadInt16() * Quantize.PositionStep, r.ReadInt16() * Quantize.PositionStep);
                    var q = Quantize.ReadRotation(r);
                    Vector3 linear = default, angular = default;
                    if (followed) { linear = Quantize.ReadSmallVector(r); angular = Quantize.ReadSmallVector(r); }
                    if (accept && t.ByKey.TryGetValue(key, out var c))
                    {
                        c.Push(new Sample { Time = time, Pose = new Pose3(Pose3.Add(origin, d), q), Ref = reference }, interval);
                        c.HostVelocity = linear; c.HostAngular = angular; c.HasVelocity = followed;
                        SamplesIn++;
                    }
                    else SamplesRefused++;
                }
                if (accept && exact) World.Snap(t);
                if (!accept || t.Prediction == null) continue;
                if (followed) t.Prediction.OnHostPose(time - from.ClockOffset - from.Ping / 1000);
                else World.SetPredicted(t, false);
            }
            if (exact) Physics.SyncTransforms();
        }

        private double RenderTime(byte owner)
        {
            foreach (var p in Peers) if (p.Id == owner) return Now + p.ClockOffset - Plugin.InterpolationDelay.Value / 1000.0;
            return 0;
        }

        // ------------------------------------------------------------------ verification and repair

        private void SendDigest()
        {
            if (!Peers.Any(p => p.Ready)) return;
            var w = new Writer(Msg.Digest);
            var list = new List<ConstructionTrack>();
            foreach (var t in World.Tracks.Values) { World.Refresh(t); if (!t.IsCharacter) list.Add(t); }
            w.Write((ushort)list.Count);
            foreach (var t in list) { w.Write(t.Id); w.Write(Fingerprint(t)); w.Write(World.ShapeOf(t)); }
            foreach (var p in Peers) if (p.Ready) SendTo(p, w.Done());
        }

        private static uint Fingerprint(ConstructionTrack t) => t.Hash * 2 + (t.Construction.IsFrozen ? 1u : 0u);

        /// <summary>A difference seen twice in a row, unchanged on both sides, is not just an action still on its way.</summary>
        private void OnDigest(Reader r)
        {
            var host = new Dictionary<ushort, (uint print, float shape)>();
            for (int n = r.ReadUInt16(); n > 0; n--) { ushort id = r.ReadUInt16(); host[id] = (r.ReadUInt32(), r.ReadSingle()); }
            var found = new Dictionary<ushort, uint>();
            foreach (var kv in host)
            {
                var t = World.Find(kv.Key);
                if (t != null) World.Refresh(t);
                uint mine = t == null ? 0 : Fingerprint(t);
                if (mine != kv.Value.print) found[kv.Key] = mine * 31 + kv.Value.print;
                else if (Math.Abs(World.ShapeOf(t) - kv.Value.shape) > 0.02f + 0.0005f * t.PartCount) found[kv.Key] = mine * 31 + 7;
            }
            foreach (var t in World.Tracks.Values)
            {
                World.Refresh(t);
                if (!t.IsCharacter && !host.ContainsKey(t.Id)) found[t.Id] = Fingerprint(t) * 31 + 1;
            }
            var confirmed = found.Where(f => _suspects.TryGetValue(f.Key, out uint before) && before == f.Value).Select(f => f.Key).ToArray();
            _suspects.Clear();
            foreach (var f in found) _suspects[f.Key] = f.Value;
            if (confirmed.Length == 0) return;
            Log.Warn("Out of sync, asking the host again for: " + string.Join(", ", confirmed));
            var w = new Writer(Msg.ResyncRequest);
            w.Write(Epoch); w.Write((ushort)confirmed.Length);
            foreach (var id in confirmed) w.Write(id);
            SendTo(Host, w.Done());
            _suspects.Clear();
        }

        private void OnResyncRequest(Peer p, Reader r)
        {
            int n = Math.Min(r.ReadUInt16(), (ushort)4096);
            var w = new Writer(Msg.ResyncData);
            w.Write((ushort)n);
            for (; n > 0; n--)
            {
                ushort id = r.ReadUInt16();
                var t = World.Find(id);
                if (t != null) World.Refresh(t);
                bool send = t != null && !t.IsCharacter;
                w.Write(id); w.Write(send);
                if (!send) continue;
                w.Write(t.Editor); w.Write(t.User); w.Write(t.Construction.BuilderPlayerID);
                w.Blob(Game.SaveConstruction(t.Construction));
                t.ForceSend = true;
            }
            SendTo(p, w.Done());
        }

        private void OnResyncData(Reader r)
        {
            var add = new List<(ushort id, byte editor, byte user, byte builder, byte[] data)>();
            for (int n = r.ReadUInt16(); n > 0; n--)
            {
                ushort id = r.ReadUInt16();
                if (r.ReadBoolean()) add.Add((id, r.ReadByte(), r.ReadByte(), r.ReadByte(), r.Blob()));
                var t = World.Find(id);
                if (t != null && !t.IsCharacter) Game.Destroy(t.Construction);
                Repairs++;
            }
            World.Rescan(0);
            ushort c = Game.LastConstructionId, p = Game.LastPartId;
            foreach (var a in add)
            {
                try { Game.LoadConstruction(a.data, World.NoPlayer, a.builder); }
                catch (Exception e) { Log.Exception("LoadConstruction", e); }
            }
            Game.LastConstructionId = c; Game.LastPartId = p;
            World.Rescan(0);
            foreach (var a in add) { var t = World.Find(a.id); if (t != null) { t.User = a.user; World.SetEditor(t, a.editor); } }
        }

        // ------------------------------------------------------------------ shared settings

        private void SendVariables()
        {
            if (!Peers.Any(p => p.Ready)) return;
            _variables ??= Game.SharedVariables();
            var w = new Writer(Msg.Variables);
            int countAt = w.Length; ushort count = 0;
            w.Write((ushort)0);
            foreach (var v in _variables)
            {
                string name = v.name;
                var data = Game.Save(v);
                if (_sentVariables.TryGetValue(name, out var before) && before.AsSpan().SequenceEqual(data)) continue;
                _sentVariables[name] = data;
                w.Write(name); w.Blob(data); count++;
            }
            if (count == 0) return;
            w.PatchUInt16(countAt, count);
            foreach (var p in Peers) if (p.Ready) SendTo(p, w.Done());
        }

        private void OnVariables(Reader r)
        {
            _variables ??= Game.SharedVariables();
            for (int n = r.ReadUInt16(); n > 0; n--)
            {
                string name = r.ReadString();
                var data = r.Blob();
                var v = _variables.FirstOrDefault(o => o.name == name);
                if (v == null) continue;
                try { Game.Load(v, data); } catch (Exception e) { Log.Exception("Variable " + name, e); }
            }
        }

        // ------------------------------------------------------------------ main loop

        public void Update()
        {
            Rpc.RequestDepth = 0;
            foreach (var t in _transports.ToArray()) t.Poll();
            if (Current != this) return;

            if (IsHost)
                foreach (var p in Peers.ToArray())
                    if (!p.Authenticated && Now - p.ConnectedAt > 10) { Peers.Remove(p); p.Link.Close(); }

            if (Now >= _nextSecond)
            {
                _nextSecond = Now + 1;
                var w = new Writer(Msg.Ping); w.Write(Now);
                foreach (var p in Peers) if (p.Link != null && p.Authenticated) SendTo(p, w.Done());
            }
            if (_nextSnapshot != null && !_loadingSnapshot)
            {
                var next = _nextSnapshot;
                _nextSnapshot = null;
                OnSnapshot(Host, next);
                if (Current != this) return;
            }
            if (!SceneReady) return;

            while (_waiting.Count > 0)
            {
                var (sender, r) = _waiting.Dequeue();
                try
                {
                    var msg = (Msg)r.ReadByte();
                    if (msg == Msg.Rpc) { r.ReadByte(); r.ReadByte(); Rpc.Apply(sender, r); }
                    else HandleInScene(msg, r);
                }
                catch (Exception e) { Log.Exception("Message en attente", e); }
            }

            // Pausing would freeze this machine's constructions for everybody.
            if (Time.timeScale == 0f && Peers.Any(p => p.Ready)) Time.timeScale = 1f;

            World.Rescan(MyId);
            if (Now >= _nextProbe)
            {
                _nextProbe = Now + 0.1;
                ProbeLocalPlayer();
                World.Watch(Plugin.SharedBuilding.Value);
            }
            Players.Flush();
            if (Now >= _nextState)
            {
                // Vehicles driven by guests go out twice as often as the rest.
                _nextState = Math.Max(_nextState + 0.5 / Plugin.SendRate.Value, Now);
                _halfTick = !_halfTick;
                SendPoses(false);
            }
            if (IsHost && Now >= _nextDigest) { _nextDigest = Now + DigestPeriod; SendDigest(); SendVariables(); }
        }

        public void FixedUpdate()
        {
            if (!SceneReady) return;
            World.ApplyRemote(RenderTime);
            Players.FixedUpdate();
        }

        /// <summary>Guest: ask for the whole scene as if joining again.</summary>
        public void RequestFullResync()
        {
            if (IsHost || !SceneReady) return;
            var ids = World.Tracks.Values.Where(t => !t.IsCharacter).Select(t => t.Id).ToArray();
            var w = new Writer(Msg.ResyncRequest);
            w.Write(Epoch); w.Write((ushort)ids.Length);
            foreach (var id in ids) w.Write(id);
            SendTo(Host, w.Done());
        }

        public Vector3? CharacterPosition(byte player)
        {
            foreach (var t in World.Tracks.Values)
                if (t.CharacterPlayer == player && t.Composites.Count > 0) return t.Construction.Position;
            return null;
        }
    }
}
