using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.Core;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.GearBlocks.Game;
using SmashHammer.GearBlocks.Player;
using SmashHammer.GearBlocks.Toolbox;
using SmashHammer.Network;
using SmashHammer.Variables;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>Access to the parts of the game the mod relies on.</summary>
    internal static class Game
    {
        private static PopulateConstructionsAsset _populate;
        private static GameLoader _loader;

        public static PopulateConstructionsAsset Populate => _populate != null ? _populate : _populate = Asset<PopulateConstructionsAsset>();
        public static GameLoader Loader => _loader != null ? _loader : _loader = Scene<GameLoader>();
        public static NetworkConnect Connect => SingletonMonoBehaviour<NetworkConnect>.Instance;

        public static T Asset<T>() where T : UnityEngine.Object
        {
            var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<T>());
            return all.Length > 0 ? all[0].TryCast<T>() : null;
        }

        public static T Scene<T>() where T : UnityEngine.Object
        {
            var o = UnityEngine.Object.FindAnyObjectByType(Il2CppType.Of<T>());
            return o == null ? null : o.TryCast<T>();
        }

        /// <summary>255 while in the main menu.</summary>
        public static byte LocalPlayerId
        {
            get { var c = Connect; return c == null ? World.NoPlayer : c.localPlayerNetworkIDVar.Value; }
            set => Connect.localPlayerNetworkIDVar.Value = value;
        }

        /// <summary>False in the main menu (which is a scene like any other for the game) and while a level loads.</summary>
        public static bool InScene => LocalPlayerId != World.NoPlayer && Populate != null && Populate.isGameReady && LocalPlayer != null;

        public static Player LocalPlayer => IDMonoBehaviour<Player>.GetInstance(LocalPlayerId);

        public static bool HasCharacter(byte player)
        {
            var list = new List<(ushort key, IntPtr value)>();
            Raw.Dictionary(IDMonoBehaviour<Construction>.Instances.Pointer, list);
            foreach (var (_, ptr) in list) if (new Construction(ptr).CharacterPlayerID == player) return true;
            return false;
        }

        public static ushort LastConstructionId
        {
            get => IDMonoBehaviour<Construction>.lastAllocedID;
            set => IDMonoBehaviour<Construction>.lastAllocedID = value;
        }

        public static ushort LastPartId
        {
            get => IDMonoBehaviour<PartDescriptor>.lastAllocedID;
            set => IDMonoBehaviour<PartDescriptor>.lastAllocedID = value;
        }

        // ---- whole scene ----

        public static byte[] SaveScene()
        {
            var ms = new Il2CppSystem.IO.MemoryStream();
            var loader = Loader;
            if (!SceneState.Serialize(ms, loader.currentSceneState.LevelName, loader.persistedRegistry, PersistedSaveMode.SyncToClient))
                throw new InvalidOperationException("The game could not serialize the scene");
            return ms.ToArray();
        }

        public static bool LoadScene(byte[] data, byte playerId)
        {
            if (LocalPlayerId == World.NoPlayer) Connect.StartServer();
            LocalPlayerId = playerId;
            return Loader.LoadScene(new Il2CppStructArray<byte>(data));
        }

        // ---- one construction ----

        public static byte[] SaveConstruction(Construction c)
        {
            var ms = new Il2CppSystem.IO.MemoryStream();
            ConstructionSerialize.SerializeConstruction(ms, true, c, new Vector3(0, 0, 0), true, true, c.CharacterPlayerID, c.BuilderPlayerID, null);
            return ms.ToArray();
        }

        public static void LoadConstruction(byte[] data, byte characterPlayer, byte builderPlayer)
        {
            var p = Populate;
            var c = ConstructionSerialize.DeserializeConstruction(new Il2CppSystem.IO.MemoryStream(new Il2CppStructArray<byte>(data)), true,
                p.constructionsPool, p.compositesPool, p.partDatabase, characterPlayer, builderPlayer);
            if (c == null) return;
            c.Activate();
            c.WasModified();
        }

        public static void Destroy(Construction c) => Populate.DestroyConstruction(c);

        // ---- shared settings (time of day, gravity...) flagged by the game itself as "sync to network clients" ----

        public static List<VariableAssetBase> SharedVariables()
        {
            var r = new List<VariableAssetBase>();
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<VariableAssetBase>()))
            {
                var v = o.TryCast<VariableAssetBase>();
                if (v != null && v.SyncToNetworkClients) r.Add(v);
            }
            return r;
        }

        public static byte[] Save(VariableAssetBase v)
        {
            var ms = new Il2CppSystem.IO.MemoryStream();
            var w = new Il2CppSystem.IO.BinaryWriter(ms);
            v.Serialize(w);
            w.Flush();
            return ms.ToArray();
        }

        public static void Load(VariableAssetBase v, byte[] data) =>
            v.Deserialize(new Il2CppSystem.IO.BinaryReader(new Il2CppSystem.IO.MemoryStream(new Il2CppStructArray<byte>(data))));
    }

    /// <summary>Where the local player sits, and what they are building.</summary>
    internal sealed class LocalPlayerProbe
    {
        private Player _player;
        private PlayerLocker _locker;
        private PartSelection _selection;
        private readonly List<IntPtr> _ptrs = new List<IntPtr>();

        public PartDescriptor Seat { get; private set; }
        public PlayerLocker Locker => _locker;

        public void Collect(HashSet<IntPtr> building)
        {
            building.Clear();
            Seat = null;
            var p = Game.LocalPlayer;
            if (p == null) { _player = null; return; }
            if (_player == null || _player.Pointer != p.Pointer || _locker == null || _selection == null)
            {
                _player = p;
                _locker = p.GetComponentInChildren<PlayerLocker>(true);
                _selection = p.GetComponentInChildren<PartSelection>(true);
            }
            if (_locker != null && _locker.IsLocked) Seat = _locker.LockedTo;
            if (_selection != null)
            {
                Raw.Set(_selection.SelectedParts.Pointer, _ptrs);
                // One part is enough per construction, and selections can be huge.
                IntPtr last = IntPtr.Zero;
                int compOff = _ptrs.Count > 0 ? Raw.Offset(Raw.Class(_ptrs[0]), "parentComposite") : 0;
                foreach (var part in _ptrs)
                {
                    var comp = Raw.Ptr(part, compOff);
                    if (comp == IntPtr.Zero) continue;
                    var c = Raw.Ptr(comp, Raw.Offset(Raw.Class(comp), "parentConstruction"));
                    if (c == IntPtr.Zero || c == last) continue;
                    last = c;
                    if (new Construction(c).IsFrozen) building.Add(c);
                }
            }
        }
    }
}
