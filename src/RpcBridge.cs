using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.Core;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.Network;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    internal enum RpcKind : byte
    {
        Local,    // the player's own tools, camera, seat...
        Global,   // spawn, destroy, attach, freeze, link...: always replayed on the other machines
        Part,     // state of a given part: replayed if it comes from the player or from the machine simulating it
        HostOnly, // scene-wide settings
        Level,    // loading a scene
    }

    /// <summary>
    /// The game routes every action through NetworkRemoteMethods, a leftover of its own client/server design, with payloads
    /// already serialized. The "server to all players" half of those calls is what gets replayed on the other machines.
    /// </summary>
    internal sealed class RpcBridge
    {
        private readonly Session _session;
        private readonly Dictionary<IntPtr, RpcKind?> _kinds = new Dictionary<IntPtr, RpcKind?>();
        private bool _applying;
        public int RequestDepth;
        public int Sent, Applied, Missing;

        public RpcBridge(Session session) { _session = session; }

        private RpcKind Classify(uint handle, out Construction construction)
        {
            construction = null;
            if (!NetworkRemoteMethods.remoteMethods.TryGetValue(handle, out var d) || d == null) return RpcKind.Local;
            var target = d.Target;
            if (target == null) return RpcKind.Local;
            var klass = Raw.Class(target.Pointer);
            if (!_kinds.TryGetValue(klass, out var kind))
            {
                switch (Raw.ClassName(target.Pointer))
                {
                    case "PopulateConstructionsAsset":
                    case "ConstructionOperationsAsset":
                    case "AttachmentOperationsAsset":
                    case "PartBehaviourOperationsAsset": kind = RpcKind.Global; break;
                    case "GameSimulationAsset":
                    case "Boundary": kind = RpcKind.HostOnly; break;
                    case "GameLoader": kind = RpcKind.Level; break;
                    default: kind = null; break; // depends on the instance
                }
                _kinds[klass] = kind;
            }
            if (kind.HasValue) return kind.Value;
            var part = target.TryCast<Component>()?.GetComponentInParent<PartDescriptor>();
            if (part == null) return RpcKind.Local;
            construction = part.ParentConstruction;
            return RpcKind.Part;
        }

        /// <summary>The game is about to run a "server to all players" method. Returns false to prevent it.</summary>
        public bool OnBroadcast(uint handle, Il2CppStructArray<byte> data)
        {
            var kind = Classify(handle, out var construction);
            if (_applying) return kind == RpcKind.Local; // consequences are replayed on their own, as sent by the originator
            // While a scene loads, its parts initialise themselves on every machine: nothing to tell the others.
            if (!_session.SceneReady && (kind == RpcKind.Part || kind == RpcKind.HostOnly)) return true;
            switch (kind)
            {
                case RpcKind.Level: _session.OnLocalLevelChange(); return true;
                case RpcKind.HostOnly:
                    if (!_session.IsHost) return false;
                    break;
                case RpcKind.Global: break;
                case RpcKind.Part:
                    if (RequestDepth == 0 && !_session.OwnsForRpc(construction)) return false;
                    break;
                default: return true;
            }
            Send(handle, data);
            return true;
        }

        /// <summary>The game is about to run a "player to server" method. Returns false to prevent it.</summary>
        public bool OnRequest(uint handle)
        {
            if (!_applying && RequestDepth > 0) return true;
            var kind = Classify(handle, out var construction);
            if (_applying) return kind == RpcKind.Local;
            if (kind == RpcKind.Part && construction != null) _session.WantOwnership(construction);
            return true;
        }

        private void Send(uint handle, Il2CppStructArray<byte> data)
        {
            var w = new Writer(Msg.Rpc);
            w.Write(_session.MyId);
            w.Write(_session.Epoch);
            // New parts and constructions are numbered from these counters: with the same start, all machines get the same IDs.
            w.Write(Game.LastConstructionId);
            w.Write(Game.LastPartId);
            w.Write(handle);
            w.Blob(data == null ? Array.Empty<byte>() : (byte[])data);
            _session.SendToSynced(w.Done(), null);
            Sent++;
#if AUTOTEST
            Log.Info("[RPC] " + Describe(handle) + " depth=" + RequestDepth);
#endif
        }

        #if AUTOTEST
        private static string Describe(uint handle)
        {
            if (!NetworkRemoteMethods.remoteMethods.TryGetValue(handle, out var d)) return handle.ToString("x");
            return Raw.ClassName(d.Target.Pointer) + "." + d.Method.Name;
        }
#endif

        public void Apply(byte sender, Reader r)
        {
            ushort lastConstruction = r.ReadUInt16(), lastPart = r.ReadUInt16();
            uint handle = r.ReadUInt32();
            var data = r.Blob();

            var kind = Classify(handle, out _);
            if (kind == RpcKind.Local || kind == RpcKind.Level || (kind == RpcKind.HostOnly && sender != 0)) { Missing++; return; }

            _session.World.Rescan(_session.MyId); // what was created here since the last frame is ours, not the sender's
            ushort myConstruction = Game.LastConstructionId, myPart = Game.LastPartId;
            Game.LastConstructionId = lastConstruction;
            Game.LastPartId = lastPart;
            _applying = true;
            try
            {
                SingletonMonoBehaviour<NetworkRemoteMethods>.Instance.CallRemoteMethod(handle, new Il2CppStructArray<byte>(data));
                Applied++;
            }
            catch (Exception e) { Log.Exception("Rpc " + handle.ToString("x"), e); }
            finally
            {
                _applying = false;
                Game.LastConstructionId = myConstruction;
                Game.LastPartId = myPart;
            }
            _session.World.Rescan(sender);
        }
    }
}
