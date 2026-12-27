using System;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.GearBlocks.Environment;
using SmashHammer.GearBlocks.Game;
using SmashHammer.GearBlocks.Toolbox;
using SmashHammer.Network;

namespace GearBlocksMultiplayer
{
    [HarmonyPatch]
    internal static class Patches
    {
        private static Session S => Session.Current;

        [HarmonyPrefix, HarmonyPatch(typeof(NetworkRemoteMethods), nameof(NetworkRemoteMethods.CallFromServerToAllPlayers))]
        private static bool Broadcast(uint methodHandle, Il2CppStructArray<byte> data)
        {
            if (S == null) { Session.OnBroadcastWithoutSession(methodHandle); return true; }
            try { return S.Rpc.OnBroadcast(methodHandle, data); }
            catch (Exception e) { Log.Exception("Broadcast", e); return true; }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(NetworkRemoteMethods), nameof(NetworkRemoteMethods.CallFromServerToSpecificPlayer))]
        private static bool Specific(byte playerID) => S == null || playerID == Game.LocalPlayerId;

        [HarmonyPrefix, HarmonyPatch(typeof(NetworkRemoteMethods), nameof(NetworkRemoteMethods.CallFromPlayerToServer))]
        private static bool RequestBegin(uint methodHandle, Il2CppStructArray<byte> data)
        {
            if (S == null) return true;
            bool run = true;
            try { run = S.Rpc.OnRequest(methodHandle, data); }
            catch (Exception e) { Log.Exception("Request", e); }
            S.Rpc.RequestDepth++;
            return run;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(NetworkRemoteMethods), nameof(NetworkRemoteMethods.CallFromPlayerToServer))]
        private static void RequestEnd()
        {
            if (S != null && S.Rpc.RequestDepth > 0) S.Rpc.RequestDepth--;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(PopulateConstructionsAsset), nameof(PopulateConstructionsAsset.OnGameReady))]
        private static void ReadyBegin()
        {
            try { S?.OnSceneLoading(); } catch (Exception e) { Log.Exception("OnSceneLoading", e); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PopulateConstructionsAsset), nameof(PopulateConstructionsAsset.OnGameReady))]
        private static void ReadyEnd()
        {
            try { S?.OnSceneReady(); } catch (Exception e) { Log.Exception("OnSceneReady", e); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Construction), nameof(Construction.WasModified))]
        private static void Modified(Construction __instance) => S?.World.MarkDirty(__instance.Pointer);

        [HarmonyPostfix, HarmonyPatch(typeof(Construction), nameof(Construction.SetFrozen))]
        private static void FrozenChanged(Construction __instance) => S?.World.MarkDirty(__instance.Pointer);

        [HarmonyPrefix, HarmonyPatch(typeof(NetworkConnect), nameof(NetworkConnect.Disconnect))]
        private static void Disconnect() => Session.Stop("Retour au menu");

        // Guests: what acts on the physics happens on the host.

        private static bool Guest => S != null && !S.IsHost && S.SceneReady;

        private static bool Tool(Players.ToolAction action, Il2CppStructArray<byte> data)
        {
            if (!Guest) return true;
            try { S.Players.OnLocalTool(action, data); } catch (Exception e) { Log.Exception("Tool", e); }
            return false;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(GrabberTool), nameof(GrabberTool.ToServer_RequestBeginGrab))]
        private static bool GrabBegin(Il2CppStructArray<byte> data) => Tool(Players.ToolAction.Grab, data);

        [HarmonyPrefix, HarmonyPatch(typeof(GrabberTool), nameof(GrabberTool.ToServer_RequestEndGrab))]
        private static bool GrabEnd(Il2CppStructArray<byte> data) => Tool(Players.ToolAction.Release, data);

        [HarmonyPrefix, HarmonyPatch(typeof(GrabberTool), nameof(GrabberTool.ToServer_RequestShove))]
        private static bool Shove(Il2CppStructArray<byte> data) => Tool(Players.ToolAction.Shove, data);

        [HarmonyPrefix, HarmonyPatch(typeof(Targeter), nameof(Targeter.BeginUse))]
        private static void UseBegin(PartDescriptor useablePart) { if (Guest) S.Players.OnLocalUse(useablePart, true); }

        [HarmonyPrefix, HarmonyPatch(typeof(Targeter), nameof(Targeter.EndUse))]
        private static void UseEnd(PartDescriptor useablePart) { if (Guest) S.Players.OnLocalUse(useablePart, false); }

        // Reactions of the game to the physics of a construction are decided by the machine which simulates it, and by no other.

        private static bool Mine(Construction c) => S == null || c == null || S.OwnsForRpc(c);

        [HarmonyPrefix, HarmonyPatch(typeof(Construction), nameof(Construction.OnOutOfBoundsError))]
        private static bool OutOfBounds(Construction __instance) => Mine(__instance);

        [HarmonyPrefix, HarmonyPatch(typeof(Construction), nameof(Construction.OnPhysicsForceRangeError))]
        private static bool ForceRange(Construction __instance) => Mine(__instance);

        [HarmonyPrefix, HarmonyPatch(typeof(Composite), nameof(Composite.OnJointBreak))]
        private static bool JointBreak(Composite __instance) => Mine(__instance.parentConstruction);

        [HarmonyPrefix, HarmonyPatch(typeof(BelowGroundZone), nameof(BelowGroundZone.OnTriggerEnter))]
        private static bool BelowGround(UnityEngine.Collider other)
        {
            if (S == null) return true;
            var part = other.GetComponentInParent<PartDescriptor>();
            return part == null || Mine(part.ParentConstruction);
        }

        // A guest must not overwrite their own automatic saves with somebody else's scene.
        [HarmonyPrefix, HarmonyPatch(typeof(AutoQuickSave), nameof(AutoQuickSave.Save))]
        private static bool AutoSave()
        {
#if AUTOTEST
            return false;
#else
            return S == null || S.IsHost;
#endif
        }
    }
}
