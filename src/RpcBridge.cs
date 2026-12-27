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
        private bool _forcing;
        private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();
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
                case RpcKind.Global:
                    // Damage comes from the physics, which only the host runs. Payloads start with the player and the cause.
                    if (!_session.IsHost && RequestDepth == 0 && data != null && data.Length > 1 && data[1] == (byte)InvokedBy.Damage) return false;
                    break;
                case RpcKind.Part:
                    if (RequestDepth == 0 && !_forcing && !_session.OwnsForRpc(construction)) return false;
                    if (RequestDepth > 0 && NameOf(handle) == "FromServer_SetIsActivated") _session.SetUser(construction, _session.MyId);
                    break;
                default: return true;
            }
            if (kind == RpcKind.Global) _session.SendExactPoses();
            Send(handle, data);
            return true;
        }

        /// <summary>The game is about to run a "player to server" method. Returns false to prevent it.</summary>
        public bool OnRequest(uint handle, Il2CppStructArray<byte> data)
        {
            var kind = Classify(handle, out var construction);
            if (_applying) return kind == RpcKind.Local;
            if (kind == RpcKind.Part && !_session.IsHost && NameOf(handle) == ControlMethod) _session.Players.OnLocalControl(handle, data, construction);
            return true;
        }

        private const string ControlMethod = "ToServer_SetControlValue";

        private string NameOf(uint handle)
        {
            if (_names.TryGetValue(handle, out var name)) return name;
            if (!NetworkRemoteMethods.remoteMethods.TryGetValue(handle, out var d) || d == null) return "";
            return _names[handle] = d.Method.Name;
        }

        public bool IsControl(uint handle, out Construction construction) => Classify(handle, out construction) == RpcKind.Part && NameOf(handle) == ControlMethod;

        /// <summary>Runs a method of the game on this machine only.</summary>
        public void RunHere(uint handle, byte[] data)
        {
            if (NetworkRemoteMethods.remoteMethods.ContainsKey(handle))
                SingletonMonoBehaviour<NetworkRemoteMethods>.Instance.CallRemoteMethod(handle, new Il2CppStructArray<byte>(data));
        }

        /// <summary>What the action broadcasts reaches the others even if it does not come from the player.</summary>
        public void Force(Action action)
        {
            _forcing = true;
            try { action(); }
            finally { _forcing = false; }
        }

        private void Send(uint handle, Il2CppStructArray<byte> data)
        {
            var w = new Writer(Msg.Rpc);
            w.Write(_session.MyId);
            w.Write(_session.Epoch);
            w.Write(RequestDepth > 0);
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
            bool byPlayer = r.ReadBoolean();
            ushort lastConstruction = r.ReadUInt16(), lastPart = r.ReadUInt16();
            uint handle = r.ReadUInt32();
            var data = r.Blob();

            var kind = Classify(handle, out var construction);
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
                if (byPlayer && kind == RpcKind.Part && NameOf(handle) == "FromServer_SetIsActivated") _session.SetUser(construction, sender);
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
