using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    [BepInPlugin(Guid, DisplayName, Version)]
    public sealed class Plugin : BasePlugin
    {
        public const string Guid = "popgreenabs.gearblocks.multiplayer";
        public const string DisplayName = "GearBlocks Multiplayer";
        public const string Version = "0.3.0";

        internal static ConfigEntry<KeyCode> MenuKey;
        internal static ConfigEntry<int> Port, SendRate, InterpolationDelay;
        internal static ConfigEntry<bool> AllowIp, SharedBuilding, Predict;
        internal static ConfigEntry<string> LastAddress;

        public override void Load()
        {
            GearBlocksMultiplayer.Log.Source = Log;
            MenuKey = Config.Bind("Interface", "MenuKey", KeyCode.F8, "Touche qui ouvre le menu multijoueur");
            SharedBuilding = Config.Bind("Jeu", "SharedBuilding", true, "Pouvoir modifier une construction gelee par un autre joueur");
            AllowIp = Config.Bind("Reseau", "AllowIp", false, "Accepter aussi les connexions par adresse IP quand on heberge");
            Predict = Config.Bind("Reseau", "PredictOwnVehicle", true, "Invite : simuler aussi sur ce PC le vehicule conduit, pour qu'il reagisse tout de suite");
            Port = Config.Bind("Reseau", "Port", 27886, "Port TCP des connexions par adresse IP");
            LastAddress = Config.Bind("Reseau", "LastAddress", "127.0.0.1", "Derniere adresse utilisee");
            SendRate = Config.Bind("Reseau", "UpdatesPerSecond", 30, new ConfigDescription("Positions envoyees par seconde", new AcceptableValueRange<int>(5, 60)));
            InterpolationDelay = Config.Bind("Reseau", "DisplayDelay", 80, new ConfigDescription("Retard d'affichage de ce que simulent les autres, en ms (plus = plus fluide)", new AcceptableValueRange<int>(30, 500)));

            new Harmony(Guid).PatchAll(typeof(Patches));
            AddComponent<Behaviour>();
            Log.LogInfo(DisplayName + " " + Version + " ready, menu on " + MenuKey.Value);
        }

        public sealed class Behaviour : MonoBehaviour
        {
            public Behaviour(IntPtr ptr) : base(ptr) { }

            private void Update()
            {
                try
                {
                    Application.runInBackground = true;
                    Overlay.Update();
                    Session.Current?.Update();
#if AUTOTEST
                    AutoTest.Update();
#endif
                }
                catch (Exception e) { GearBlocksMultiplayer.Log.Exception("Update", e); }
            }

            private void FixedUpdate()
            {
                try { Session.Current?.FixedUpdate(); }
                catch (Exception e) { GearBlocksMultiplayer.Log.Exception("FixedUpdate", e); }
            }

            private void OnGUI()
            {
                try { Overlay.OnGUI(); }
                catch (Exception e) { GearBlocksMultiplayer.Log.Exception("OnGUI", e); }
            }

            private void OnApplicationQuit() => Session.Stop("fermeture du jeu");
        }
    }
}
