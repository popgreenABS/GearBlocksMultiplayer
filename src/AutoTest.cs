#if AUTOTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.GearBlocks.Construction;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>Two instances on the same machine play a scenario (GBMP_TEST=host / guest) and log what they see. Not in release builds.</summary>
    internal static class AutoTest
    {
        private static readonly string Role = Environment.GetEnvironmentVariable("GBMP_TEST");
        private static readonly string Level = Environment.GetEnvironmentVariable("GBMP_LEVEL") ?? "Flat Plane";
        private const int Port = 27999;
        private static double _start = -1, _together = -1, _nextTry;
        private static int _step;
        private static long _lastTick;
        private static bool Host => Role == "host";

        private static void Say(string s) => Log.Info("[TEST] " + s);

        private sealed class Step { public double At; public string Name; public Action Run; }
        private static List<Step> _steps;

        private static ushort Newest(string what)
        {
            var s = Session.Current;
            var id = s.World.Tracks.Values.Where(t => !t.IsCharacter && t.Owner == s.MyId).Select(t => t.Id).DefaultIfEmpty((ushort)0).Max();
            Say(what + " -> construction " + id);
            return id;
        }

        private static void Spawn(string name, float x, float z) =>
            Game.Populate.SmashHammer_GearBlocks_Construction_IPopulateConstructions_SpawnConstruction(name, 1, new SmashHammer.Scripting.Vector3Proxy(new Vector3(x, 1.5f, z)), true);

        private static ushort _a, _b, _dup;
        private static Il2CppStructArray<ushort> Ids(params ushort[] ids) => new Il2CppStructArray<ushort>(ids);
        private static ConstructionOperationsAsset Ops => Game.Populate.constructionOperations;
        private static AttachmentOperationsAsset Att => Game.Populate.attachmentOperations;
        private static byte Me => Session.Current.MyId;

        private static readonly string Scenario = Environment.GetEnvironmentVariable("GBMP_SCRIPT") ?? "a";
        private static bool _rejoin;
        private static int _photo;

        private static List<Step> Script() => Scenario == "b" ? ScriptB() : Scenario == "c" ? ScriptC() : Scenario == "d" ? ScriptD() : Scenario == "e" ? ScriptE() : Host
            ? new List<Step>
            {
                new Step { At = 2, Name = "spawn go-kart", Run = () => Spawn("Go-kart", 6, 6) },
                new Step { At = 5, Name = "unfreeze it", Run = () => { _a = Newest("host kart"); Ops.OnToggleConstructionsFrozen(Ids(_a)); } },
                new Step { At = 17, Name = "spawn buggy", Run = () => Spawn("4WD Buggy", -6, 6) },
                new Step { At = 20, Name = "explode buggy", Run = () => { _b = Newest("host buggy"); Att.DeleteAllConstructionAttachments(Me, InvokedBy.Player, _b); } },
                new Step { At = 24, Name = "chat", Run = () => Session.Current.Chat("bonjour, ça marche ?") },
                new Step { At = 26, Name = "paint", Run = () => Paint() },
                new Step { At = 27, Name = "resize", Run = Resize },
                new Step { At = 28, Name = "undo x2", Run = () => { Game.Populate.undoHistory.Undo(); Game.Populate.undoHistory.Undo(); } },
                new Step { At = 31, Name = "report paint", Run = ReportPaint },
            }
            : new List<Step>
            {
                new Step { At = 8, Name = "spawn trolley", Run = () => Spawn("Trolley", 6, -6) },
                new Step { At = 10, Name = "take the host's kart and push it", Run = () => { _a = Session.Current.World.Tracks.Values.First(t => !t.IsCharacter && t.Owner == 0).Id; Session.Current.WantOwnership(Session.Current.World.Find(_a).Construction); } },
                new Step { At = 11, Name = "push", Run = () => { var t = Session.Current.World.Find(_a); Say("owner of kart is " + t.Owner); foreach (var c in t.Composites) if (!c.Body.isKinematic) c.Body.linearVelocity = new Vector3(4, 0, 2); } },
                new Step { At = 14, Name = "duplicate kart", Run = () => Game.Populate.OnDuplicateConstruction(_a) },
                new Step { At = 20, Name = "explode duplicate at the same time as the host", Run = () => { _dup = Newest("guest duplicate"); Att.DeleteAllConstructionAttachments(Me, InvokedBy.Player, _dup); } },
                new Step { At = 25, Name = "destroy kart", Run = () => Game.Populate.OnDestroyConstructions(Ids(_a)) },
                new Step { At = 31, Name = "report paint", Run = ReportPaint },
            };

        private static void Undo(bool redo)
        {
            var h = Game.Populate.undoHistory;
            Say("history index " + h.Index + " allowed " + h.AddCommandsAllowed + " constructions " + Session.Current.World.Tracks.Count);
            if (redo) h.Redo(); else h.Undo();
        }

        private static void Resize()
        {
            foreach (var t in Session.Current.World.Tracks.Values.Where(x => !x.IsCharacter).OrderBy(x => x.Id))
                foreach (var p in t.Construction.Parts)
                {
                    var proc = p.TryCast<PartDescriptorProcedural>();
                    if (proc == null) continue;
                    bool ok = proc.SetSize(new SmashHammer.Scripting.Vector3Proxy(new Vector3(1, 1, 3)), true);
                    if (!ok) continue;
                    Say("resized part " + p.ID + " of " + t.Id + ", mass " + t.Construction.mass);
                    return;
                }
        }

        private static ushort FirstOf(byte owner) => Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter && t.Owner == owner).Select(t => t.Id).DefaultIfEmpty((ushort)0).Min();

        private static List<Step> ScriptB() => Host
            ? new List<Step>
            {
                new Step { At = 1, Name = "ui spawn buggy", Run = () => Game.Populate.OnSpawnConstruction("4WD Buggy", 1) },
                new Step { At = 2.5, Name = "undo spawn", Run = () => Undo(false) },
                new Step { At = 3.5, Name = "redo spawn", Run = () => Undo(true) },
                new Step { At = 13, Name = "spawn kart", Run = () => Spawn("Go-kart", 6, 6) },
                                new Step { At = 17, Name = "unfreeze all", Run = () => Ops.OnToggleConstructionsFrozen(Ids(Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter).Select(t => t.Id).ToArray())) },
                new Step { At = 23, Name = "end", Run = ReportPaint },
            }
            : new List<Step>
            {
                new Step { At = 4, Name = "try to take what the host is editing", Run = () => { _a = FirstOf(0); Session.Current.WantOwnership(Session.Current.World.Find(_a).Construction); } },
                new Step { At = 5, Name = "result", Run = () => Say("owner is " + Session.Current.World.Find(_a).Owner + " (0 expected)") },
                new Step { At = 6, Name = "ui spawn trolley", Run = () => Game.Populate.OnSpawnConstruction("Trolley", 1) },
                new Step { At = 19, Name = "guest freezes the host kart", Run = () => { var t = Session.Current.World.Tracks.Values.First(x => !x.IsCharacter && x.PartCount == 49); Ops.OnToggleConstructionsFrozen(Ids(t.Id)); } },
                new Step { At = 23, Name = "end", Run = ReportPaint },
            };

        private static PlayerLockToBehaviour SeatOf(ConstructionTrack t)
        {
            foreach (var p in t.Construction.Parts)
            {
                var s = p.GetComponentInChildren<PlayerLockToBehaviour>(true);
                if (s != null) return s;
            }
            throw new Exception("no seat in construction " + t.Id);
        }

        private static float SeatDistance()
        {
            var w = Session.Current.World;
            var kart = w.Tracks.Values.FirstOrDefault(t => !t.IsCharacter && t.PartCount == 49);
            var guest = w.Tracks.Values.FirstOrDefault(t => t.CharacterPlayer == 1);
            if (kart == null || guest == null) return -1;
            var seat = SeatOf(kart);
            var a = seat.transform.position; var b = guest.Construction.Position;
            return (float)Math.Sqrt(Pose3.SqrLength(Pose3.Sub(a, b)));
        }

        private static void Shot(string name) => ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Environment.GetEnvironmentVariable("GBMP_SHOTS") ?? ".", name + ".png"), 1);

        private static int _echo;

        private static void LookAt(Vector3 target)
        {
            var me = Game.LocalPlayer;
            var d = Pose3.Sub(target, me.transform.position);
            me.SetYawPitch((float)(Math.Atan2(d.x, d.z) * 180 / Math.PI), 10);
        }

        private static void SteamCheck()
        {
            Say("steam init " + Steam.Init() + ", name known " + (Steam.MyName != "") + ", friends in game " + Steam.FriendsInGame(true).Count);
            Say("steam send to self -> result " + Steam.Send(Steam.MyId, new byte[] { 1, 2, 3 }, true, 72));
        }

        private static void SteamReceive()
        {
            Steam.Accept(Steam.MyId);
            Steam.Receive(72, (from, d) => { _echo++; Say("steam echo " + d.Length + " bytes, from self " + (from == Steam.MyId)); });
        }

        private static List<Step> ScriptD()
        {
            var l = Host
                ? new List<Step>
                {
                    new Step { At = 1, Name = "spawn kart", Run = () => Spawn("Go-kart", 6, 6) },
                    new Step { At = 3, Name = "unfreeze", Run = () => Ops.OnToggleConstructionsFrozen(Ids(FirstOf(0))) },
                    new Step { At = 4, Name = "steam", Run = SteamCheck },
                    new Step { At = 5, Name = "steam receive", Run = SteamReceive },
                    new Step { At = 7, Name = "steam receive", Run = SteamReceive },
                    new Step { At = 9, Name = "menu", Run = () => { Session.Current.Chat("salut !"); Overlay.SetOpen(true); } },
                    new Step { At = 10, Name = "photo", Run = () => Shot("host_menu") },
                    new Step { At = 11, Name = "menu closed", Run = () => Overlay.SetOpen(false) },
                    new Step { At = 12, Name = "photo", Run = () => { var g = Session.Current.CharacterPosition(1).Value; LookAt(g); } },
                    new Step { At = 12.4, Name = "photo", Run = () => Shot("host_game") },
                }
                : new List<Step>
                {
                    new Step { At = 5, Name = "sit", Run = () =>
                        {
                            var t = Session.Current.World.Tracks.Values.First(x => !x.IsCharacter && x.PartCount == 49);
                            var seat = SeatOf(t);
                            Game.LocalPlayer.GetComponentInChildren<PlayerLocker>(true).LockToPart(seat);
                        } },
                    new Step { At = 7, Name = "drive", Run = () => { var t = Session.Current.World.Tracks.Values.First(x => !x.IsCharacter && x.PartCount == 49); Say("owner " + t.Owner + " (1 expected)"); foreach (var c in t.Composites) c.Body.linearVelocity = new Vector3(5, 0, 0); } },
                };
            foreach (var s in new[] { 6, 8, 9, 10, 11, 12, 13 }) l.Add(new Step { At = s + 0.5, Name = "seat distance", Run = () => Say("guest to seat: " + SeatDistance().ToString("0.000", CultureInfo.InvariantCulture)) });
            l.Add(new Step { At = 15, Name = "end", Run = ReportPaint });
            return l.OrderBy(s => s.At).ToList();
        }

        private static ConstructionTrack Vehicle() =>
            Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter).OrderByDescending(t => t.PartCount).First();

        private static void LookAtVehicle()
        {
            var c = Vehicle().Composites[0].Current.P;
            LookAt(c);
        }

        /// <summary>Pictures for the README.</summary>
        private static List<Step> ScriptE() => Host
            ? new List<Step>
            {
                new Step { At = 1, Name = "spawn", Run = () => { var p = Game.LocalPlayer.transform.position;
                    Game.Populate.SmashHammer_GearBlocks_Construction_IPopulateConstructions_SpawnConstruction(Environment.GetEnvironmentVariable("GBMP_VEHICLE") ?? "4WD Buggy", 1,
                        new SmashHammer.Scripting.Vector3Proxy(new Vector3(p.x + 0.5f, p.y + 0.5f, p.z + 3.2f)), true); } },
                new Step { At = 3, Name = "unfreeze", Run = () => Ops.OnToggleConstructionsFrozen(Ids(Vehicle().Id)) },
                new Step { At = 8.2, Name = "look", Run = LookAtVehicle },
                new Step { At = 8.8, Name = "photo", Run = () => Shot("vehicle") },
                new Step { At = 9.5, Name = "menu", Run = () => { Session.Current.Chat("Jolie voiture !"); Overlay.SetOpen(true); } },
                new Step { At = 10.5, Name = "photo", Run = () => Shot("menu") },
                new Step { At = 12, Name = "end", Run = ReportPaint },
            }
            : new List<Step>
            {
                new Step { At = 4, Name = "sit", Run = () => Game.LocalPlayer.GetComponentInChildren<PlayerLocker>(true).LockToPart(SeatOf(Vehicle())) },
                new Step { At = 12, Name = "end", Run = ReportPaint },
            };

        private static List<Step> ScriptC() => Host
            ? new List<Step>
            {
                new Step { At = 16, Name = "host changes level", Run = () => { _together = 1e9; Game.Loader.OnNewScene("Concrete Pad"); } },
            }
            : new List<Step>
            {
                new Step { At = 6, Name = "guest leaves", Run = () => { Session.Stop("test"); _rejoin = true; } },
            };

        private static void Paint()
        {
            var t = Session.Current.World.Tracks.Values.First(x => !x.IsCharacter);
            Say("painting a part of " + t.Id);
            foreach (var p in t.Construction.Parts) if (p.GetComponentInChildren<PartPaint>(true) != null) { PaintPart(p); return; }
        }

        private static void PaintPart(PartDescriptor p)
        {
            var paint = p.GetComponentInChildren<PartPaint>(true);
            Say("paint part " + p.ID + ": " + (paint != null ? paint.Apply(new Color32(250, 10, 20, 255)).ToString() : "no paint component"));
        }

        private static void ReportPaint()
        {
            var red = new List<ushort>();
            foreach (var t in Session.Current.World.Tracks.Values)
                foreach (var p in t.Construction.Parts)
                {
                    var paint = p.GetComponentInChildren<PartPaint>(true);
                    if (paint == null) continue;
                    var c = paint.TargetColourGamma;
                    if (c.r == 250 && c.g == 10 && c.b == 20) red.Add(p.ID);
                }
            Say("PAINTED parts: " + string.Join(",", red.OrderBy(x => x)));
        }

        public static void Update()
        {
            if (Role == null) return;
            if (_start < 0) _start = Session.Now;
            var s = Session.Current;
            if (s == null)
            {
                if ((_together >= 0 && !_rejoin) || Session.Now < _nextTry) return;
                _nextTry = Session.Now + 1;
                if (Session.Now - _start < 2 || Game.Connect == null || Game.Loader == null) return;
                if (!Host)
                {
                    if (Scenario == "d" && _photo < 3)
                    {
                        if (_photo == 0) Overlay.SetOpen(true); else if (_photo == 1) Shot("guest_menu"); else Overlay.SetOpen(false);
                        _photo++;
                        return;
                    }
                    Session.JoinIp("127.0.0.1", Port, "test");
                    return;
                }
                if (Game.LocalPlayerId == World.NoPlayer)
                {
                    Say("start server and load " + Level);
                    Game.Connect.StartServer();
                    if (Level.StartsWith("save:")) Game.Loader.OnLoadScene(Level.Substring(5), 0); else Game.Loader.OnNewScene(Level);
                }
                else if (Game.InScene) Say("hosting: " + Session.StartHost(false, true, Port, "test", true));
                return;
            }
            if (_together < 0)
            {
                if (!s.SceneReady || !s.Peers.Any(p => p.Ready)) return;
                _together = Session.Now;
                _steps = Script();
                Say("both ready");
            }
            double t = Session.Now - _together;
            while (_step < _steps.Count && t >= _steps[_step].At)
            {
                var st = _steps[_step++];
                Say("STEP " + st.Name);
                try { st.Run(); } catch (Exception e) { Log.Error("[TEST] step failed: " + e); }
            }
            long tick = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000;
            if (tick != _lastTick) { _lastTick = tick; Dump(s, tick); }
        }

        private static void Dump(Session s, long tick)
        {
            var sb = new StringBuilder();
            var ci = CultureInfo.InvariantCulture;
            foreach (var t in s.World.Tracks.Values.OrderBy(t => t.Id))
            {
                s.World.Refresh(t);
                var c = t.Composites.OrderBy(x => x.Key).FirstOrDefault();
                var pose = c == null ? default : c.Current.Transform(c.KeyLocal);
                sb.Append(t.Id).Append(',').Append(t.CharacterPlayer).Append(',').Append(t.Owner).Append(',').Append(t.PartCount).Append(',').Append(t.Hash.ToString("x"))
                  .Append(',').Append(t.Construction.IsFrozen ? 1 : 0).Append(',').Append(t.Construction.BuilderPlayerID)
                  .Append(',').Append(pose.P.x.ToString("0.000", ci)).Append(',').Append(pose.P.y.ToString("0.000", ci)).Append(',').Append(pose.P.z.ToString("0.000", ci)).Append(',').Append(t.Construction.mass.ToString("0.00", ci)).Append('|');
            }
            Log.Info($"[DUMP] {tick} rpc={s.Rpc.Sent}/{s.Rpc.Applied}/{s.Rpc.Missing} fix={s.Repairs},out={s.BytesOut / 1024}k,st={s.StatesIn}/{s.SamplesIn}/{s.SamplesRefused},mv={s.World.Moved}/{s.World.FixedTicks},ts={Time.timeScale.ToString("0.0", ci)} {sb}");
        }
    }
}
#endif
