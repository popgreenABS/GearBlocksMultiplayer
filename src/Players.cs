using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.Core;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.GearBlocks.Toolbox;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>
    /// What makes the other players real players for the game: where they sit, which controls answer to them, what they hold.
    /// The game itself gives every control to "player 0", since it only knows one player.
    /// </summary>
    internal sealed class Players
    {
        private const double ControlPeriod = 1.0 / 60;
        private const double SeatTolerance = 1.5;
        private const double AimTimeout = 1.5;
        private const double RemoteControlTime = 10;

        public enum ToolAction : byte { Grab, Release, Shove }

        private sealed class Grab
        {
            public GameObject Object;
            public Aim Aim;
            public Rigidbody Body;
            public Pose3 Target;
            public bool Active;
            public double SeenAt;
        }

        private readonly Session _session;
        private readonly LocalPlayerProbe _probe = new LocalPlayerProbe();
        /// <summary>Player -> part they sit on.</summary>
        private readonly Dictionary<byte, ushort> _seats = new Dictionary<byte, ushort>();
        private readonly Dictionary<byte, ushort> _using = new Dictionary<byte, ushort>();
        private readonly Dictionary<byte, Grab> _grabs = new Dictionary<byte, Grab>();
        private readonly Dictionary<uint, byte[]> _controls = new Dictionary<uint, byte[]>();
        private double _nextControls, _nextAim;
        private bool _grabbing;

        public int ControlsIn;

        public Players(Session session) { _session = session; }

        private World World => _session.World;
        private byte Me => _session.MyId;
        public PartDescriptor Seat => _probe.Seat;

        public void Clear()
        {
            _seats.Clear(); _using.Clear(); _controls.Clear();
            _grabbing = false;
            foreach (var g in _grabs.Values) Destroy(g);
            _grabs.Clear();
        }

        private static void Destroy(Grab g)
        {
            if (g.Object == null) return;
            if (g.Active) g.Aim.UnlockPart();
            UnityEngine.Object.Destroy(g.Object);
        }

        private static PartDescriptor Part(ushort id) => id == World.NoPart ? null : IDMonoBehaviour<PartDescriptor>.GetInstance(id);

        private ConstructionTrack TrackOf(ushort part)
        {
            var p = Part(part);
            return p == null ? null : World.Find(p.ParentConstruction);
        }

        // ------------------------------------------------------------------ seats

        /// <summary>Ten times per second.</summary>
        public void Update(HashSet<IntPtr> building)
        {
            _probe.Collect(building);
            ushort seat = _probe.Seat != null ? _probe.Seat.ID : World.NoPart;
            if (seat != SeatOf(Me))
            {
                SetSeat(Me, seat);
                var w = new Writer(Msg.Seat);
                w.Write(Me); w.Write(_session.Epoch); w.Write(seat);
                _session.SendToSynced(w.Done(), null);
            }
            if (seat != World.NoPart) KeepSeatMine(seat);
            CheckSeats();
            AssignControls();
            Follow();
        }

        private ushort SeatOf(byte player) => _seats.TryGetValue(player, out ushort p) ? p : World.NoPart;

        private void SetSeat(byte player, ushort part)
        {
            if (part == World.NoPart) _seats.Remove(player);
            else
            {
                _seats[player] = part;
                var t = TrackOf(part);
                if (t != null) t.User = player;
            }
            AssignControls();
        }

        public void OnSeat(Peer from, Reader r)
        {
            byte player = r.ReadByte();
            r.ReadByte(); // epoch, checked by the session
            ushort part = r.ReadUInt16();
            if (_session.IsHost)
            {
                player = from.Id;
                if (part != World.NoPart && _seats.Any(s => s.Key != player && s.Value == part))
                {
                    _session.SendTo(from, new Writer(Msg.Unseat).Done());
                    return;
                }
                var w = new Writer(Msg.Seat);
                w.Write(player); w.Write(_session.Epoch); w.Write(part);
                _session.SendToSynced(w.Done(), from);
            }
            SetSeat(player, part);
        }

        /// <summary>Everything the newcomer missed.</summary>
        public void SendSeats(Peer to)
        {
            foreach (var s in _seats)
            {
                var w = new Writer(Msg.Seat);
                w.Write(s.Key); w.Write(_session.Epoch); w.Write(s.Value);
                _session.SendTo(to, w.Done());
            }
        }

        /// <summary>
        /// A player can only leave a seat which remembers them. Actions replayed from the others can make it forget:
        /// remind it, so that nobody stays stuck.
        /// </summary>
        private void KeepSeatMine(ushort part)
        {
            var t = TrackOf(part);
            if (t == null) return;
            foreach (var s in t.Seats)
            {
                if (s.Part != part || (s.Behaviour.IsActivated && s.Behaviour.activatingPlayerID == Me)) continue;
                s.Behaviour.activatingPlayerID = Me;
                s.Behaviour.IsActivated = true;
            }
        }

        /// <summary>A seat shown as taken with nobody in it could never be used again. Every machine knows who sits where, so each one puts it right.</summary>
        private void CheckSeats()
        {
            double now = Session.Now;
            foreach (var t in World.Tracks.Values)
                foreach (var s in t.Seats)
                {
                    bool taken = _seats.ContainsValue(s.Part);
                    if (s.Behaviour.IsActivated == taken) { s.WrongSince = double.MaxValue; continue; }
                    if (s.WrongSince == double.MaxValue) s.WrongSince = now;
                    if (now - s.WrongSince < SeatTolerance) continue;
                    s.WrongSince = double.MaxValue;
                    if (!taken) s.Behaviour.activatingPlayerID = World.NoPlayer;
                    s.Behaviour.IsActivated = taken;
                }
        }

        public static void LeaveSeat()
        {
            var p = Game.LocalPlayer;
            var locker = p == null ? null : p.GetComponentInChildren<PlayerLocker>(true);
            if (locker == null || !p.IsLocked) return;
            var seat = locker.lockedTo;
            if (seat != null)
            {
                seat.activatingPlayerID = World.NoPlayer;
                seat.IsLocalPlayerControlling = false;
                var session = Session.Current;
                if (session == null) seat.SetIsActivated(false, false);
                else session.Rpc.Force(() => seat.SetIsActivated(false, false)); // free for the others too
            }
            locker.FromServer_Unlock(new Il2CppStructArray<byte>(0));
        }

        // ------------------------------------------------------------------ controls

        /// <summary>
        /// Controls answer to the players sitting in the construction or, when there is nobody in it, to the last one who used it
        /// (think of a radio-controlled car).
        /// </summary>
        private bool CanControl(ConstructionTrack t)
        {
            bool someone = false;
            foreach (var s in _seats)
            {
                if (TrackOf(s.Value) != t) continue;
                if (s.Key == Me) return true;
                someone = true;
            }
            return !someone && t.User == Me;
        }

        private bool SeatedIn(ConstructionTrack t) => _seats.TryGetValue(Me, out ushort seat) && TrackOf(seat) == t;

        /// <summary>Does it answer to a player who is not the host?</summary>
        private bool DrivenByGuest(ConstructionTrack t)
        {
            bool someone = false;
            foreach (var s in _seats)
            {
                if (TrackOf(s.Value) != t) continue;
                if (s.Key != 0) return true;
                someone = true;
            }
            return !someone && t.User != 0 && UsedRecently(t);
        }

        /// <summary>Radio-controlled: nobody sits in it, so only its controls tell whether somebody is driving it or it is parked.</summary>
        private static bool UsedRecently(ConstructionTrack t) => Session.Now - t.ControlledAt < RemoteControlTime;

        /// <summary>Ten times per second: which vehicles are simulated by their driver too.</summary>
        private void Follow()
        {
            foreach (var t in World.Tracks.Values)
            {
                bool drivable = !t.IsCharacter && !t.Frozen && t.Controls.Count > 0 && t.Controls.Any(c => c.IsActivated);
                if (_session.IsHost) t.Followed = drivable && t.Composites.Count <= Prediction.MaxComposites && DrivenByGuest(t);
                else World.SetPredicted(t, drivable && Plugin.Predict.Value && CanControl(t) && (SeatedIn(t) || UsedRecently(t)));
            }
        }

        public void AssignControls()
        {
            foreach (var t in World.Tracks.Values)
            {
                if (t.Controls.Count == 0 || t.IsCharacter) continue;
                bool mine = CanControl(t);
                foreach (var c in t.Controls)
                {
                    bool wanted = mine && c.IsActivated;
                    if (c.IsLocalPlayerControlling == wanted) continue;
                    c.IsLocalPlayerControlling = wanted;
                    // The game never gives a control to somebody else, so it would stay as it was, throttle included.
                    if (!wanted) Send(Handle(c), new byte[16]);
                }
            }
        }

        private static uint Handle(PartBehaviourActivatableBase control) =>
            Raw.UInt(control.Pointer, Raw.Offset(Raw.Class(control.Pointer), "setControlValueMethod"));

        private void Send(uint handle, byte[] value)
        {
            _session.Rpc.RunHere(handle, value);
            if (!_session.IsHost) _controls[handle] = value;
        }

        /// <summary>Guest: a control has moved here. The host needs it, since the physics runs there.</summary>
        public void OnLocalControl(uint handle, Il2CppStructArray<byte> value, Construction construction)
        {
            _controls[handle] = value;
            var t = World.Find(construction);
            if (t != null) t.ControlledAt = Session.Now;
        }

        public void OnControls(Peer from, Reader r)
        {
            for (int n = r.ReadUInt16(); n > 0; n--)
            {
                uint handle = r.ReadUInt32();
                var value = r.Blob();
                if (value.Length > 64 || !_session.Rpc.IsControl(handle, out var construction)) continue;
                var t = World.Find(construction);
                if (t != null) t.ControlledAt = Session.Now;
                _session.Rpc.RunHere(handle, value);
                ControlsIn++;
            }
        }

        // ------------------------------------------------------------------ wheels and levers held with the mouse

        public void OnLocalUse(PartDescriptor part, bool begin)
        {
            if (part == null) return;
            var w = new Writer(Msg.Use);
            w.Write(_session.Epoch); w.Write(part.ID); w.Write(begin);
            _session.SendToSynced(w.Done(), null);
        }

        public void OnUse(Peer from, Reader r)
        {
            ushort part = r.ReadUInt16();
            bool begin = r.ReadBoolean();
            EndUse(from.Id);
            if (!begin) return;
            _using[from.Id] = part;
            Use(part, from.Id, true);
        }

        private void EndUse(byte player)
        {
            if (_using.Remove(player, out ushort part)) Use(part, player, false);
        }

        /// <summary>Without this, the host would bring the wheel back to its centre while the guest turns it. Switches are replayed as actions.</summary>
        private static void Use(ushort id, byte player, bool begin)
        {
            var part = Part(id);
            if (part == null) return;
            foreach (var c in part.GetComponentsInChildren<ControlBehaviour>(true))
                if (begin) c.SmashHammer_GearBlocks_Construction_IUseablePartBehaviour_OnBeginUse(player);
                else c.SmashHammer_GearBlocks_Construction_IUseablePartBehaviour_OnEndUse(player);
            foreach (var c in part.GetComponentsInChildren<ControlJoystickBehaviour>(true))
                if (begin) c.SmashHammer_GearBlocks_Construction_IUseablePartBehaviour_OnBeginUse(player);
                else c.SmashHammer_GearBlocks_Construction_IUseablePartBehaviour_OnEndUse(player);
        }

        // ------------------------------------------------------------------ grabbing and shoving

        private static Pose3 LocalAim()
        {
            Game.LocalPlayer.Aim.transform.GetPositionAndRotation(out var p, out var r);
            return new Pose3(p, r);
        }

        private static void WritePose(Writer w, Pose3 p) { Quantize.WriteVector(w, p.P); Quantize.WriteRotation(w, p.R); }

        /// <summary>Guest: the game wants to grab, release or shove something.</summary>
        public void OnLocalTool(ToolAction action, Il2CppStructArray<byte> data)
        {
            var w = new Writer(Msg.Tool);
            w.Write(_session.Epoch); w.Write((byte)action);
            WritePose(w, LocalAim());
            w.Blob(data == null ? Array.Empty<byte>() : (byte[])data);
            _session.SendToSynced(w.Done(), null);
            _grabbing = action == ToolAction.Grab;
        }

        public void OnTool(Peer from, Reader r)
        {
            var action = (ToolAction)r.ReadByte();
            var pose = new Pose3(Quantize.ReadVector(r), Quantize.ReadRotation(r));
            var data = r.Blob();
            var tool = Game.LocalPlayer?.GetComponentInChildren<GrabberTool>(true);
            if (tool == null || action > ToolAction.Shove) return;

            if (!_grabs.TryGetValue(from.Id, out var g) || g.Object == null)
            {
                var o = new GameObject("Aim of " + from.Name);
                var aim = o.AddComponent(Il2CppType.Of<Aim>()).Cast<Aim>(); // adds its own kinematic rigidbody
                g = _grabs[from.Id] = new Grab { Object = o, Aim = aim, Body = o.GetComponent(Il2CppType.Of<Rigidbody>()).Cast<Rigidbody>() };
            }
            if (g.Active) { g.Aim.UnlockPart(); g.Active = false; }
            g.Target = pose;
            g.SeenAt = Session.Now;
            g.Object.transform.SetPositionAndRotation(pose.P, pose.R);
            if (action == ToolAction.Release) return;

            // The game's own code, acting from where this player is.
            var mine = tool.aim;
            tool.aim = g.Aim;
            try
            {
                var d = new Il2CppStructArray<byte>(data);
                if (action == ToolAction.Grab) { tool.ToServer_RequestBeginGrab(d); g.Active = true; }
                else tool.ToServer_RequestShove(d);
            }
            finally { tool.aim = mine; }
        }

        public void OnAim(Peer from, Reader r)
        {
            if (!_grabs.TryGetValue(from.Id, out var g)) return;
            g.Target = new Pose3(Quantize.ReadVector(r), Quantize.ReadRotation(r));
            g.SeenAt = Session.Now;
        }

        // ------------------------------------------------------------------ main loop

        /// <summary>Every frame: guests send what they do.</summary>
        public void Flush()
        {
            if (_session.IsHost) return;
            double now = Session.Now;
            if (_controls.Count > 0 && now >= _nextControls)
            {
                _nextControls = now + ControlPeriod;
                var w = new Writer(Msg.Control);
                w.Write(_session.Epoch); w.Write((ushort)_controls.Count);
                foreach (var c in _controls) { w.Write(c.Key); w.Blob(c.Value); }
                _controls.Clear();
                _session.SendToSynced(w.Done(), null);
            }
            if (_grabbing && now >= _nextAim && Game.LocalPlayer != null)
            {
                _nextAim = now + 1.0 / Plugin.SendRate.Value;
                var w = new Writer(Msg.Aim);
                w.Write(_session.Epoch);
                WritePose(w, LocalAim());
                _session.SendUnreliable(w.Done(), null);
            }
        }

        public void FixedUpdate()
        {
            foreach (var g in _grabs.Values)
            {
                if (!g.Active || g.Object == null) continue;
                if (Session.Now - g.SeenAt > AimTimeout) { g.Aim.UnlockPart(); g.Active = false; continue; }
                g.Object.transform.GetPositionAndRotation(out var p, out var r);
                float k = 1 - (float)Math.Exp(-Time.fixedDeltaTime / 0.03f);
                var next = Pose3.Lerp(new Pose3(p, r), g.Target, k);
                g.Body.MovePosition(next.P);
                g.Body.MoveRotation(next.R);
            }
        }

        public void Forget(byte player)
        {
            EndUse(player);
            _seats.Remove(player);
            if (_grabs.Remove(player, out var g)) Destroy(g);
            foreach (var t in World.Tracks.Values) if (t.User == player) t.User = 0;
            AssignControls();
        }

        /// <summary>The session is over: every control answers to the only player left, as the game does by itself.</summary>
        public void GiveBack()
        {
            Clear();
            foreach (var t in World.Tracks.Values)
            {
                foreach (var c in t.Controls) c.IsLocalPlayerControlling = c.IsActivated;
                foreach (var s in t.Seats)
                    if (s.Behaviour.IsActivated && s.Behaviour.activatingPlayerID != Me) s.Behaviour.IsActivated = false;
            }
        }
    }
}
