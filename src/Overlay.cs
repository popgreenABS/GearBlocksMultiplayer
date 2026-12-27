using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.Input;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>Menu, chat and name tags.</summary>
    internal static class Overlay
    {
        private const float MessageSeconds = 8;
        public static double LastMessageAt = double.MinValue;
        private static bool _open, _counted;
        private static Rect _window = new Rect(30, 60, 420, 520);
        private static GUI.WindowFunction _draw;
        private static string _address, _port, _password = "", _chat = "";
        private static Vector2 _scroll;
        private static List<Steam.Friend> _friends = new List<Steam.Friend>();
        private static double _nextFriends;
        private static InputController _input;
        private static Camera _camera;
        private static readonly Il2CppReferenceArray<GUILayoutOption> None = new Il2CppReferenceArray<GUILayoutOption>(0);
        private static Il2CppReferenceArray<GUILayoutOption> Width(float w) => new Il2CppReferenceArray<GUILayoutOption>(new[] { GUILayout.Width(w) });

        public static void Update()
        {
            if (Input.GetKeyDown(Plugin.MenuKey.Value)) SetOpen(!_open);
            if (!_open || Session.Now < _nextFriends) return;
            _nextFriends = Session.Now + 2;
            if (Steam.Init()) _friends = Steam.FriendsInGame(true);
        }

        internal static void SetOpen(bool open)
        {
            _open = open;
            if (open == _counted) return;
            // The game releases the mouse and ignores its own shortcuts while one of its windows is shown: count as one.
            if (_input == null) _input = Game.Scene<InputController>();
            var showing = _input == null ? null : _input.numInGameGUIShowingVar;
            if (showing == null) { _counted = false; return; }
            showing.Value = Math.Max(0, showing.Value + (open ? 1 : -1));
            _counted = open;
        }

        public static void Close() { if (_open) SetOpen(false); }

        private static float Scale => Math.Max(1f, Screen.height / 900f);
        private static float ScreenHeight => Screen.height / Scale;

        private static Camera PlayerView()
        {
            if (_camera != null && _camera.isActiveAndEnabled) return _camera;
            _camera = Camera.main;
            if (_camera == null)
            {
                var player = Game.Scene<SmashHammer.GearBlocks.Player.PlayerCamera>();
                if (player != null) _camera = player.GetComponentInChildren<Camera>();
            }
            return _camera;
        }

        public static void OnGUI()
        {
            float s = Scale;
            GUI.matrix = new Matrix4x4 { m00 = s, m11 = s, m22 = 1, m33 = 1 };
            DrawNames();
            if (!_open) { DrawMessages(); return; }
            _draw ??= DelegateSupport.ConvertDelegate<GUI.WindowFunction>(new Action<int>(Draw));
            GUI.color = new Color(0.08f, 0.09f, 0.11f, 0.93f);
            GUI.DrawTexture(_window, Texture2D.whiteTexture);
            GUI.color = Color.white;
            _window = GUILayout.Window(0x4742, _window, _draw, "Multijoueur GearBlocks", None);
        }

        private static void DrawMessages()
        {
            double age = Session.Now - LastMessageAt;
            if (age > MessageSeconds || Session.Messages.Count == 0) return;
            int n = Math.Min(5, Session.Messages.Count);
            for (int i = 0; i < n; i++)
                Shadowed(new Rect(20, ScreenHeight * 0.6f + i * 22, 700, 24), Session.Messages[Session.Messages.Count - n + i], Color.white);
        }

        private static void Shadowed(Rect r, string s, Color c)
        {
            GUI.color = new Color(0, 0, 0, 0.8f);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s);
            GUI.color = c;
            GUI.Label(r, s);
            GUI.color = Color.white;
        }

        private static void DrawNames()
        {
            var s = Session.Current;
            if (s == null || !s.SceneReady) return;
            var cam = PlayerView();
            if (cam == null) return;
            foreach (var p in s.Peers)
            {
                var pos = p.Authenticated ? s.CharacterPosition(p.Id) : null;
                if (pos == null) continue;
                var v = pos.Value;
                var sp = cam.WorldToScreenPoint(new Vector3(v.x, v.y + 1.1f, v.z));
                if (sp.z > 0.5f) Shadowed(new Rect(sp.x / Scale - 4 * p.Name.Length, ScreenHeight - sp.y / Scale - 12, 300, 24), p.Name, new Color(0.6f, 0.9f, 1f));
            }
        }

        private static void Draw(int id)
        {
            try { DrawContent(); }
            catch (Exception e) { Log.Exception("Menu", e); }
            GUI.DragWindow(new Rect(0, 0, 10000, 22));
        }

        private static void DrawContent()
        {
            _address ??= Plugin.LastAddress.Value;
            _port ??= Plugin.Port.Value.ToString();
            var s = Session.Current;
            if (Session.Status != "") GUILayout.Label(Session.Status, None);
            GUILayout.Space(6);
            if (s == null) DrawOffline(); else DrawOnline(s);
            GUILayout.Space(6);
            if (Game.InScene && GUILayout.Button("Reset le joueur (sortir et revenir au départ)", None)) { PlayerReset.Run(); Close(); }
            GUILayout.Space(6);
            GUILayout.Label("F8 pour fermer. Tout le monde doit avoir le même mod et la même version du jeu.", None);
        }

        private static int PortValue() => int.TryParse(_port, out int p) && p > 0 && p < 65536 ? p : Plugin.Port.Value;

        private static void DrawOffline()
        {
            GUILayout.BeginHorizontal(None);
            GUILayout.Label("Mot de passe (facultatif)", Width(170));
            _password = GUILayout.TextField(_password, 32, None);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);

            GUILayout.Label("HÉBERGER la partie en cours", None);
            Plugin.AllowIp.Value = GUILayout.Toggle(Plugin.AllowIp.Value, " Accepter aussi les connexions par IP (port " + PortValue() + ")", None);
            if (GUILayout.Button("Ouvrir ma partie aux amis", None)) Session.StartHost(true, Plugin.AllowIp.Value, PortValue(), _password);
            GUILayout.Space(10);

            GUILayout.Label("REJOINDRE un ami Steam", None);
            bool any = false;
            foreach (var f in _friends)
            {
                if (!f.Hosting) continue;
                any = true;
                if (GUILayout.Button("Rejoindre " + f.Name, None)) { Session.JoinSteam(f.Id, f.Name, _password); return; }
            }
            if (!any) GUILayout.Label(Steam.Available ? "Aucun ami n'héberge pour l'instant (" + _friends.Count + " en jeu)." : "Steam n'est pas disponible.", None);
            GUILayout.Space(10);

            GUILayout.Label("REJOINDRE par adresse IP", None);
            GUILayout.BeginHorizontal(None);
            _address = GUILayout.TextField(_address, 80, None);
            _port = GUILayout.TextField(_port, 5, Width(60));
            if (GUILayout.Button("Rejoindre", Width(90)))
            {
                Plugin.LastAddress.Value = _address.Trim();
                Session.JoinIp(_address.Trim(), PortValue(), _password);
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawOnline(Session s)
        {
            GUILayout.Label("Joueurs :", None);
            GUILayout.Label("  Toi" + (s.IsHost ? " (hôte)" : ""), None);
            foreach (var p in s.Peers)
            {
                if (!p.Authenticated) continue;
                string state = p.Link == null ? "" : p.Ready ? "  " + p.Ping.ToString("0") + " ms" : "  (chargement...)";
                GUILayout.Label("  " + p.Name + (p.Id == 0 ? " (hôte)" : "") + state, None);
            }
            GUILayout.Space(6);
            _scroll = GUILayout.BeginScrollView(_scroll, false, true, new Il2CppReferenceArray<GUILayoutOption>(new[] { GUILayout.Height(200) }));
            foreach (var m in Session.Messages) GUILayout.Label(m, None);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal(None);
            _chat = GUILayout.TextField(_chat, 200, None);
            if (GUILayout.Button("Envoyer", Width(80)) && _chat.Trim() != "") { s.Chat(_chat.Trim()); _chat = ""; _scroll = new Vector2(0, 1e6f); }
            GUILayout.EndHorizontal();
            if (!s.IsHost && GUILayout.Button("Resynchroniser les constructions", None)) s.RequestFullResync();
            if (GUILayout.Button(s.IsHost ? "Fermer la partie aux autres" : "Quitter la partie", None)) Session.Stop("à ta demande");
        }
    }
}
