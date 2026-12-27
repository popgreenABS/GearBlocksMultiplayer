using System;
using System.Collections.Generic;
using SmashHammer.Core;
using SmashHammer.GearBlocks.Construction;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    internal struct Sample { public double Time; public Pose3 Pose; public ushort Ref; }

    /// <summary>
    /// One rigidbody. Its origin and its rank can differ between machines, so it is identified by its smallest part ID ("key"),
    /// and what travels on the network is the pose of that part.
    /// </summary>
    internal sealed class CompositeTrack
    {
        public IntPtr Ptr;
        public Composite Composite;
        public Rigidbody Body;
        public Transform Transform;
        public ushort Key;
        public Pose3 KeyLocal;

        public Pose3 Sent; public ushort SentRef; public double SentAt = double.MinValue;

        private readonly Sample[] _ring = new Sample[12];
        private int _count;
        public Pose3 Applied; public bool HasApplied;

        // Said by the host for the vehicles driven by guests
        public Vector3 HostVelocity, HostAngular;
        public bool HasVelocity;

        public Pose3 Current { get { Transform.GetPositionAndRotation(out var p, out var r); return new Pose3(p, r); } }

        public void Push(Sample s, double interval)
        {
            if (_count > 0)
            {
                var last = _ring[_count - 1];
                if (s.Time <= last.Time) return;
                // Nothing is sent while a body is at rest: without this, it would start its next move in slow motion.
                if (s.Time - last.Time > interval * 2.5) { last.Time = s.Time - interval; Append(last); }
            }
            Append(s);
        }

        private void Append(Sample s)
        {
            if (_count == _ring.Length) { Array.Copy(_ring, 1, _ring, 0, _count - 1); _count--; }
            _ring[_count++] = s;
        }

        public bool Latest(out Sample s)
        {
            s = _count > 0 ? _ring[_count - 1] : default;
            return _count > 0;
        }

        public void ClearSamples() { _count = 0; HasApplied = false; }

        public bool Evaluate(double t, out Sample result)
        {
            result = default;
            if (_count == 0) return false;
            int i = _count - 1;
            while (i > 0 && _ring[i].Time > t) i--;
            result = _ring[i];
            if (i + 1 < _count && t > _ring[i].Time && _ring[i + 1].Ref == _ring[i].Ref)
            {
                var b = _ring[i + 1];
                result.Pose = Pose3.Lerp(_ring[i].Pose, b.Pose, (float)((t - _ring[i].Time) / (b.Time - _ring[i].Time)));
            }
            return true;
        }

        /// <summary>Velocity of the key part, used when this machine takes over the simulation.</summary>
        public bool Velocity(out Vector3 v)
        {
            v = default;
            if (_count < 2) return false;
            var a = _ring[_count - 2]; var b = _ring[_count - 1];
            double dt = b.Time - a.Time;
            if (dt < 0.005 || a.Ref != b.Ref || b.Ref != World.NoPart) return false;
            var d = Pose3.Sub(b.Pose.P, a.Pose.P);
            v = new Vector3((float)(d.x / dt), (float)(d.y / dt), (float)(d.z / dt));
            return Quantize.IsFinite(v);
        }
    }

    internal sealed class ConstructionTrack
    {
        public ushort Id;
        public IntPtr Ptr;
        public Construction Construction;
        /// <summary>Who simulates it and sends its poses. Derived from the rest, see World.UpdateOwner.</summary>
        public byte Owner;
        /// <summary>Who moves it while it is frozen, that is while it is being built.</summary>
        public byte Editor;
        /// <summary>Who used it last: its controls answer to this player when nobody sits in it.</summary>
        public byte User;
        public bool Frozen;
        public bool Dirty = true;
        public bool ForceSend = true;
        public uint Hash;
        public float Shape;
        public bool ShapeDirty = true;
        /// <summary>Host: driven by a guest, whose machine needs to know precisely what it does.</summary>
        public bool Followed;
        /// <summary>Guest: simulated here as well, because the local player drives it.</summary>
        public Prediction Prediction;
        public double PredictAfter;
        /// <summary>When a player other than the host last moved one of its controls.</summary>
        public double ControlledAt = double.MinValue;
        /// <summary>Has moved since its exact pose was last sent.</summary>
        public bool Moved = true;
        public int PartCount;
        public byte CharacterPlayer = World.NoPlayer;
        public bool IsCharacter => CharacterPlayer != World.NoPlayer;
        public List<CompositeTrack> Composites = new List<CompositeTrack>();
        public Dictionary<ushort, CompositeTrack> ByKey = new Dictionary<ushort, CompositeTrack>();
        public readonly List<PartBehaviourActivatableBase> Controls = new List<PartBehaviourActivatableBase>();
        public readonly List<SeatTrack> Seats = new List<SeatTrack>();
    }

    internal sealed class SeatTrack
    {
        public ushort Part;
        public PlayerLockToBehaviour Behaviour;
        public double WrongSince = double.MaxValue;
    }

    /// <summary>Mirror of the constructions of the scene, with who simulates each of them.</summary>
    internal sealed class World
    {
        public const ushort NoPart = ushort.MaxValue;
        public const byte NoPlayer = byte.MaxValue;
        private const float TeleportDistance = 5f;

        public readonly Dictionary<ushort, ConstructionTrack> Tracks = new Dictionary<ushort, ConstructionTrack>();
        private readonly Dictionary<IntPtr, ConstructionTrack> _byPtr = new Dictionary<IntPtr, ConstructionTrack>();
        private readonly List<(ushort key, IntPtr value)> _instances = new List<(ushort, IntPtr)>();
        private readonly List<IntPtr> _parts = new List<IntPtr>();
        private readonly List<ushort> _gone = new List<ushort>();
        private readonly HashSet<ushort> _seen = new HashSet<ushort>();
        private readonly Dictionary<IntPtr, (ushort key, IntPtr part)> _keys = new Dictionary<IntPtr, (ushort, IntPtr)>();

        public byte Me;
        /// <summary>The machine running the physics: the host, or this one once the session is over.</summary>
        public byte Simulator;
        public int Moved, FixedTicks;

        public void Clear() { Tracks.Clear(); _byPtr.Clear(); }

        public ConstructionTrack Find(ushort id) => Tracks.TryGetValue(id, out var t) ? t : null;
        public ConstructionTrack Find(Construction c) => c != null && _byPtr.TryGetValue(c.Pointer, out var t) ? t : null;

        public void MarkDirty(IntPtr construction)
        {
            if (_byPtr.TryGetValue(construction, out var t)) t.Dirty = true;
        }

        /// <summary>Picks up new and destroyed constructions. New ones are attributed to <paramref name="creator"/>, the player whose action created them.</summary>
        public void Rescan(byte creator)
        {
            Raw.Dictionary(IDMonoBehaviour<Construction>.Instances.Pointer, _instances);
            _seen.Clear();
            foreach (var (id, ptr) in _instances)
            {
                _seen.Add(id);
                if (Tracks.TryGetValue(id, out var t))
                {
                    if (t.Ptr == ptr) continue;
                    _byPtr.Remove(t.Ptr);
                }
                t = new ConstructionTrack { Id = id, Ptr = ptr, Construction = new Construction(ptr), Owner = Simulator, Editor = creator, User = creator };
                Tracks[id] = t;
                _byPtr[ptr] = t;
            }
            if (_seen.Count == Tracks.Count) return;
            _gone.Clear();
            foreach (var id in Tracks.Keys) if (!_seen.Contains(id)) _gone.Add(id);
            foreach (var id in _gone)
            {
                var t = Tracks[id];
                Tracks.Remove(id);
                if (_byPtr.TryGetValue(t.Ptr, out var u) && u == t) _byPtr.Remove(t.Ptr);
            }
        }

        public void Refresh(ConstructionTrack t)
        {
            if (!t.Dirty) return;
            t.Dirty = false;
            t.ShapeDirty = true;
            t.CharacterPlayer = t.Construction.CharacterPlayerID;
            t.Frozen = t.Construction.IsFrozen;

            Raw.List(t.Construction.Parts.Pointer, _parts);
            t.PartCount = _parts.Count;
            _keys.Clear();
            if (_parts.Count > 0)
            {
                var k = Raw.Class(_parts[0]);
                int idOff = Raw.Offset(k, "id"), compOff = Raw.Offset(k, "parentComposite");
                foreach (var p in _parts)
                {
                    var comp = Raw.Ptr(p, compOff);
                    if (comp == IntPtr.Zero) continue;
                    ushort id = Raw.UShort(p, idOff);
                    if (!_keys.TryGetValue(comp, out var cur) || id < cur.key) _keys[comp] = (id, p);
                }
                uint hash = 0;
                foreach (var p in _parts)
                {
                    var comp = Raw.Ptr(p, compOff);
                    if (comp != IntPtr.Zero) hash += Mix(((uint)Raw.UShort(p, idOff) << 16) | _keys[comp].key);
                }
                t.Hash = hash;
            }
            else t.Hash = 0;

            var old = t.ByKey;
            t.ByKey = new Dictionary<ushort, CompositeTrack>(_keys.Count);
            t.Composites.Clear();
            foreach (var kv in _keys)
            {
                if (!old.TryGetValue(kv.Value.key, out var c) || c.Ptr != kv.Key)
                {
                    c = new CompositeTrack { Ptr = kv.Key, Key = kv.Value.key, Composite = new Composite(kv.Key) };
                    c.Body = c.Composite.Rigidbody;
                    c.Transform = c.Composite.transform;
                    t.ForceSend = true;
                }
                new PartDescriptor(kv.Value.part).transform.GetPositionAndRotation(out var pp, out var pr);
                c.KeyLocal = c.Current.Relative(new Pose3(pp, pr));
                c.HasApplied = false;
                t.ByKey[c.Key] = c;
                t.Composites.Add(c);
            }
            FindBehaviours(t);
            if (t.IsCharacter && t.CharacterPlayer != Me) SetColliders(t, false);
            UpdateOwner(t);
        }

        private enum BehaviourKind : byte { Other, Control, Seat }
        private readonly Dictionary<IntPtr, BehaviourKind> _behaviourKinds = new Dictionary<IntPtr, BehaviourKind>();
        private readonly List<IntPtr> _behaviours = new List<IntPtr>();

        private void FindBehaviours(ConstructionTrack t)
        {
            t.Controls.Clear();
            t.Seats.Clear();
            if (_parts.Count == 0) return;
            var k = Raw.Class(_parts[0]);
            int idOff = Raw.Offset(k, "id"), behavioursOff = Raw.Offset(k, "<Behaviours>k__BackingField");
            foreach (var p in _parts)
            {
                Raw.Array(Raw.Ptr(p, behavioursOff), _behaviours);
                foreach (var b in _behaviours)
                {
                    var klass = Raw.Class(b);
                    if (!_behaviourKinds.TryGetValue(klass, out var kind))
                    {
                        switch (Raw.ClassName(b))
                        {
                            case "ControlAnalogBehaviour":
                            case "ControlAnalogDualAxisBehaviour":
                            case "ControlKeyBehaviour":
                            case "ControlMultiKeyBehaviour": kind = BehaviourKind.Control; break;
                            case "PlayerLockToBehaviour": kind = BehaviourKind.Seat; break;
                            default: kind = BehaviourKind.Other; break;
                        }
                        _behaviourKinds[klass] = kind;
                    }
                    if (kind == BehaviourKind.Control) t.Controls.Add(new PartBehaviourActivatableBase(b));
                    else if (kind == BehaviourKind.Seat) t.Seats.Add(new SeatTrack { Part = Raw.UShort(p, idOff), Behaviour = new PlayerLockToBehaviour(b) });
                }
            }
        }

        /// <summary>The characters of the other players are only shown: solid, they would jam the vehicle they sit in.</summary>
        public static void SetColliders(ConstructionTrack t, bool enabled)
        {
            foreach (var c in t.Composites)
                foreach (var collider in c.Composite.GetComponentsInChildren<Collider>(true)) collider.enabled = enabled;
        }

        private static uint Mix(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
            return x;
        }

        public void SetPredicted(ConstructionTrack t, bool wanted)
        {
            if (t.Prediction != null && (!wanted || t.Prediction.Failed || !t.Prediction.Follows()))
            {
                if (t.Prediction.Failed) t.PredictAfter = t.Prediction.RetryAt;
                if (t.Owner != Me) t.Prediction.End();
                t.Prediction = null;
            }
            if (wanted && t.Prediction == null && Session.Now >= t.PredictAfter) t.Prediction = Prediction.Begin(t);
        }

        /// <summary>Puts it where its owner has just said it is, without waiting for the interpolation.</summary>
        public void Snap(ConstructionTrack t)
        {
            foreach (var c in t.Composites)
            {
                if (!c.Latest(out var s) || s.Ref != NoPart) continue;
                var target = Pose3.ParentOf(s.Pose, c.KeyLocal);
                c.Transform.SetPositionAndRotation(target.P, target.R);
                c.Applied = target; c.HasApplied = true;
            }
        }

        /// <summary>
        /// How far the parts of each rigid group are from each other, as one number: it does not depend on where the construction is
        /// nor on how its joints are turned. Tells whether parts were attached at the same place on two machines.
        /// </summary>
        public float ShapeOf(ConstructionTrack t)
        {
            if (!t.ShapeDirty) return t.Shape;
            t.ShapeDirty = false;
            float sum = 0;
            Raw.List(t.Construction.Parts.Pointer, _parts);
            if (_parts.Count > 1)
            {
                int compOff = Raw.Offset(Raw.Class(_parts[0]), "parentComposite");
                var keys = new Dictionary<IntPtr, Vector3>();
                foreach (var c in t.Composites) keys[c.Ptr] = c.Current.Transform(c.KeyLocal).P;
                foreach (var p in _parts)
                    if (keys.TryGetValue(Raw.Ptr(p, compOff), out var key))
                        sum += (float)Math.Sqrt(Pose3.SqrLength(Pose3.Sub(new PartDescriptor(p).transform.position, key)));
            }
            return t.Shape = sum;
        }

        /// <summary>Ten times per second.</summary>
        public void Watch(bool shareBuilding)
        {
            foreach (var t in Tracks.Values)
            {
                if (t.IsCharacter) continue;
                if (t.Construction.IsFrozen != t.Frozen) t.Dirty = true;
                // The game only lets one player build a frozen construction, the one it is reserved to. The reservation is only read on the
                // machine of the player who builds: when it names each player on their own machine, everybody can build.
                byte builder = t.Frozen ? Me : NoPlayer;
                if (shareBuilding && t.Construction.BuilderPlayerID != builder) t.Construction.BuilderPlayerID = builder;
                Refresh(t);
            }
        }

        public void SetEditor(ConstructionTrack t, byte editor)
        {
            t.Editor = editor;
            if (t.Dirty) Refresh(t); else UpdateOwner(t);
        }

        /// <summary>The session is over: everything is simulated here again.</summary>
        public void TakeOver()
        {
            Simulator = Me;
            foreach (var t in Tracks.Values) { t.Editor = t.User = Me; if (t.Dirty) Refresh(t); else UpdateOwner(t); }
        }

        /// <summary>
        /// Physics runs on one machine only. What is frozen has no physics: whoever is building it moves it on their own machine,
        /// so that building stays immediate. Every player moves their own character.
        /// </summary>
        private void UpdateOwner(ConstructionTrack t)
        {
            byte owner = t.IsCharacter ? t.CharacterPlayer : t.Frozen ? t.Editor : Simulator;
            if (t.Owner == owner) return;
            bool wasMine = t.Owner == Me;
            t.Owner = owner;
            if (owner == Me)
            {
                foreach (var c in t.Composites)
                {
                    c.Composite.UpdateIsKinematic(false);
                    if (!c.Body.isKinematic && c.Velocity(out var v)) c.Body.linearVelocity = v;
                    c.ClearSamples();
                }
                t.ForceSend = true;
            }
            else if (wasMine) foreach (var c in t.Composites) c.ClearSamples();
        }

        /// <summary>Moves what the other players simulate. Must run in FixedUpdate.</summary>
        public void ApplyRemote(Func<byte, double> renderTime)
        {
            FixedTicks++;
            for (int pass = 0; pass < 2; pass++) // bodies attached to another one (a seated player) go last
                foreach (var t in Tracks.Values)
                {
                    try
                    {
                        if (pass == 0) Refresh(t); // may give it back to this machine
                        if (t.Owner == Me) continue;
                        if (t.Prediction != null) { if (pass == 0) t.Prediction.Step(); continue; }
                        double time = renderTime(t.Owner);
                        foreach (var c in t.Composites)
                        {
                            if (pass == 0 && !c.Body.isKinematic) c.Body.isKinematic = true;
                            if (!c.Evaluate(time, out var s) || (s.Ref != NoPart) != (pass == 1)) continue;
                            var key = s.Pose;
                            if (s.Ref != NoPart)
                            {
                                var part = IDMonoBehaviour<PartDescriptor>.GetInstance(s.Ref);
                                if (part == null) continue;
                                part.transform.GetPositionAndRotation(out var rp, out var rr);
                                key = new Pose3(rp, rr).Transform(key);
                            }
                            var target = Pose3.ParentOf(key, c.KeyLocal);
                            if (c.HasApplied && Pose3.Near(c.Applied, target, 1e-4f, 1e-8f))
                            {
                                // Check now and then that the game has not moved it behind our back.
                                if ((FixedTicks + c.Key) % 100 != 0 || Pose3.Near(c.Current, target, 0.01f, 1e-5f)) continue;
                                c.HasApplied = false;
                            }
                            if (!c.HasApplied || Pose3.SqrLength(Pose3.Sub(c.Applied.P, target.P)) > TeleportDistance * TeleportDistance)
                                c.Transform.SetPositionAndRotation(target.P, target.R);
                            c.Body.MovePosition(target.P);
                            c.Body.MoveRotation(target.R);
                            c.Applied = target; c.HasApplied = true; Moved++;
                        }
                    }
                    catch (Exception e) { t.Dirty = true; Log.Exception("ApplyRemote", e); }
                }
        }
    }
}
