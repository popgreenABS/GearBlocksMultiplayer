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
        public byte Owner;
        public bool Dirty = true;
        public bool ForceSend = true;
        public uint Hash;
        public int PartCount;
        public byte CharacterPlayer = World.NoPlayer;
        public bool IsCharacter => CharacterPlayer != World.NoPlayer;
        public List<CompositeTrack> Composites = new List<CompositeTrack>();
        public Dictionary<ushort, CompositeTrack> ByKey = new Dictionary<ushort, CompositeTrack>();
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
        public int Moved, FixedTicks;

        public void Clear() { Tracks.Clear(); _byPtr.Clear(); }

        public ConstructionTrack Find(ushort id) => Tracks.TryGetValue(id, out var t) ? t : null;
        public ConstructionTrack Find(Construction c) => c != null && _byPtr.TryGetValue(c.Pointer, out var t) ? t : null;

        public void MarkDirty(IntPtr construction)
        {
            if (_byPtr.TryGetValue(construction, out var t)) t.Dirty = true;
        }

        /// <summary>Picks up new and destroyed constructions. New ones belong to <paramref name="ownerOfNew"/>, the player whose action created them.</summary>
        public void Rescan(byte ownerOfNew)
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
                t = new ConstructionTrack { Id = id, Ptr = ptr, Construction = new Construction(ptr), Owner = ownerOfNew };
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
            t.CharacterPlayer = t.Construction.CharacterPlayerID;
            if (t.IsCharacter) t.Owner = t.CharacterPlayer;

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
        }

        private static uint Mix(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
            return x;
        }

        /// <summary>The game reserves a frozen construction to the player who froze it; lift that so that friends can build together.</summary>
        public void ShareBuilding()
        {
            foreach (var t in Tracks.Values)
                if (!t.IsCharacter && t.Construction.BuilderPlayerID != NoPlayer) t.Construction.BuilderPlayerID = NoPlayer;
        }

        public void SetOwner(ConstructionTrack t, byte owner)
        {
            if (t.Owner == owner) return;
            bool wasMine = t.Owner == Me;
            t.Owner = owner;
            Refresh(t);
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
                    if (t.Owner == Me) continue;
                    try
                    {
                        if (pass == 0) Refresh(t);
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
