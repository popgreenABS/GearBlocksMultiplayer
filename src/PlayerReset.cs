using System;
using SmashHammer.GearBlocks.Player;
using SmashHammer.GearBlocks.Toolbox;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>Gets the local player out of any situation: seat, tool, blocked movement, fall.</summary>
    internal static class PlayerReset
    {
        public static void Run()
        {
            var player = Game.LocalPlayer;
            if (!Game.InScene || player == null) { Session.Notify("Charge d'abord une partie."); return; }
            Step("outil", () =>
            {
                var grabber = player.GetComponentInChildren<GrabberTool>(true);
                if (grabber != null && grabber.isGrabbing) grabber.EndGrab();
            });
            Step("siège", Players.LeaveSeat);
            Step("déplacement", () =>
            {
                var physics = player.characterPhysics;
                if (player.IsLocked) player.SetIsLocked(false);
                player.IsFreeFlightEnabled = false;
                if (physics.localPlayerMovementDisabledVar != null) physics.localPlayerMovementDisabledVar.Value = false;
                if (player.localPlayerMouseLookDisabledVar != null) player.localPlayerMouseLookDisabledVar.Value = false;
                if (Time.timeScale == 0f) Time.timeScale = 1f;
            });
            Step("position", () =>
            {
                PlayerSpawnZone.GetSpawnLocation(out var position, out var orientation);
                // Not on top of each other when several players start again at the same place.
                byte id = Game.LocalPlayerId;
                position = new Vector3(position.x + 1.5f * id, position.y + 0.3f, position.z);
                var body = player.characterPhysics.characterRigidbody;
                if (!body.isKinematic) { body.linearVelocity = default; body.angularVelocity = default; }
                player.transform.SetPositionAndRotation(position, orientation);
                body.position = position;
            });
            Step("personnage", () =>
            {
                if (!Game.HasCharacter(Game.LocalPlayerId)) Game.Populate.SpawnCharacterConstruction();
            });
            Session.Notify("Joueur réinitialisé.");
        }

        private static void Step(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Log.Exception("Reset " + what, e); }
        }
    }
}
