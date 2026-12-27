#if AUTOTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SmashHammer.GearBlocks.Construction;
using SmashHammer.GearBlocks.Toolbox;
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
        private static PartSelection Selection => Game.LocalPlayer.GetComponentInChildren<PartSelection>(true);
        private static ConstructionOperationsAsset Ops => Game.Populate.constructionOperations;
        private static AttachmentOperationsAsset Att => Game.Populate.attachmentOperations;
        private static byte Me => Session.Current.MyId;

        private static readonly string Scenario = Environment.GetEnvironmentVariable("GBMP_SCRIPT") ?? "a";
        private static bool _rejoin;
        private static int _photo;

        private static List<Step> Script() => Scenario == "b" ? ScriptB() : Scenario == "c" ? ScriptC() : Scenario == "d" ? ScriptD() : Scenario == "e" ? ScriptE() : Scenario == "f" ? ScriptF() : Scenario == "g" ? ScriptG() : Scenario == "h" ? ScriptH() : Scenario == "i" ? ScriptI() : Host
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
                new Step { At = 10, Name = "remember the host kart", Run = () => _a = Session.Current.World.Tracks.Values.First(t => !t.IsCharacter && t.User == 0).Id },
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
                new Step { At = 4, Name = "try to take what the host is editing", Run = () => { _a = FirstOf(0); Selection.SelectConstruction(Session.Current.World.Find(_a).Construction, SelectMode.ClearAdd, false); } },
                new Step { At = 5, Name = "result", Run = () => { Say("owner is " + Session.Current.World.Find(_a).Owner + " (0 expected)"); Selection.DeselectAll(); } },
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

        // ---- i: time between a control and what the driver sees, and how smooth it is (GBMP_LAG = delay in each direction, in ms)

        private static string _reacting;
        private static double _pressedAt, _lastFrame;
        private static Vector3 _pressedFrom, _lastPosition, _lastVelocity;
        private static float _worstJolt;
        private static bool _watching;

        private static Vector3 Body(float z)
        {
            var t = VehicleAt(z);
            return t.ByKey[t.ByKey.Keys.Min()].Transform.position;
        }

        private static void Press(string what, float value)
        {
            float mine = Host ? HostZ : GuestZ;
            _reacting = what; _pressedAt = Session.Now; _pressedFrom = Body(mine);
            foreach (var c in Controls(VehicleAt(mine))) if (c.IsLocalPlayerControlling) c.SetControlValue(value);
        }

        private static void WatchVehicle()
        {
            if (Scenario != "i" || Session.Current == null || !_watching) return;
            var p = Body(Host ? HostZ : GuestZ);
            double now = Session.Now, dt = now - _lastFrame;
            if (_reacting != null && Pose3.SqrLength(Pose3.Sub(p, _pressedFrom)) > 0.02f * 0.02f)
            {
                Say($"REACT {_reacting}: {((now - _pressedAt) * 1000).ToString("0", CultureInfo.InvariantCulture)} ms");
                _reacting = null;
            }
            if (_lastFrame > 0 && dt > 0.001 && dt < 0.1)
            {
                var d = Pose3.Sub(p, _lastPosition);
                var v = new Vector3((float)(d.x / dt), (float)(d.y / dt), (float)(d.z / dt));
                float jolt = (float)Math.Sqrt(Pose3.SqrLength(Pose3.Sub(v, _lastVelocity))) * (float)dt;
                if (jolt > _worstJolt) _worstJolt = jolt;
                _lastVelocity = v;
            }
            _lastPosition = p; _lastFrame = now;
        }

        private static void Obstacles()
        {
            if (!Host || Environment.GetEnvironmentVariable("GBMP_OBSTACLES") == null) return;
            foreach (var (x, z) in new[] { (4f, 0f), (-4f, 0f), (0f, 4f), (0f, -4f) }) Spawn("Wooden Palette", x, GuestZ + z);
        }

        private static List<Step> ScriptI()
        {
            float mine = Host ? HostZ : GuestZ;
            string me = Host ? "host" : "guest";
            return new List<Step>
            {
                new Step { At = 1, Name = "spawn", Run = () => Spawn(Environment.GetEnvironmentVariable("GBMP_VEHICLE") ?? "Go-kart", 0, mine) },
                new Step { At = 2, Name = "obstacles", Run = Obstacles },
                new Step { At = 3, Name = "unfreeze", Run = () => Ops.OnToggleConstructionsFrozen(Ids(Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter && t.Frozen && t.User == Me).Select(t => t.Id).ToArray())) },
                new Step { At = 5, Name = "sit", Run = () => UseSeat(VehicleAt(mine)) },
                new Step { At = 7.5, Name = "press", Run = () => { _watching = true; Press(me + " starts", 1f); } },
                new Step { At = 9.5, Name = "release", Run = () => { foreach (var c in Controls(VehicleAt(mine))) if (c.IsLocalPlayerControlling) c.SetControlValue(0f); } },
                new Step { At = 13, Name = "smooth", Run = () => { Say($"SMOOTH {me}: worst jolt {(_worstJolt * 100).ToString("0.0", CultureInfo.InvariantCulture)} cm in one frame, predicted={(VehicleAt(mine).Prediction == null ? "no" : $"yes corrections={VehicleAt(mine).Prediction.Corrections} repairs={VehicleAt(mine).Prediction.Repairs} gap={VehicleAt(mine).Prediction.Gap * 100:0.0} cm")}, {(Session.Current.Peers.Count > 0 ? Session.Current.Peers[0].Ping : 0).ToString("0")} ms ping"); _watching = false; } },
                new Step { At = 14, Name = "end", Run = ReportPaint },
            };
        }

        // ---- h: building with the builder tool: take a part off, move it away, bring it back, attach it again

        private static readonly Dictionary<string, (ushort part, Vector3 home)> _moving = new Dictionary<string, (ushort, Vector3)>();

        private static ConstructionTrack Palette(bool ofGuest) =>
            Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter && (t.Id >= 7000) == ofGuest).OrderByDescending(t => t.PartCount).First();

        private static string Counts()
        {
            int parts = 0, attachments = 0, constructions = 0;
            foreach (var t in Session.Current.World.Tracks.Values)
            {
                if (t.IsCharacter) continue;
                constructions++;
                foreach (var p in t.Construction.Parts) { parts++; attachments += p.Attachments.Associated.Count; }
            }
            return $"constructions={constructions} parts={parts} attachments={attachments}";
        }

        private static readonly Dictionary<bool, ushort[]> _loose = new Dictionary<bool, ushort[]>();

        private static PartDescriptor PartOf(ushort id) => SmashHammer.Core.IDMonoBehaviour<PartDescriptor>.GetInstance(id);

        // parts keep their number on every machine: both list the same ones
        private static void List(bool ofGuest)
        {
            var ids = new List<ushort>();
            foreach (var p in Palette(ofGuest).Construction.Parts) ids.Add(p.ID);
            _loose[ofGuest] = ids.OrderBy(x => x).ToArray();
        }

        private static int _taken;

        private static void Take(string what, bool ofGuest)
        {
            var part = PartOf(_loose[ofGuest][_taken++ * 2 + (Host ? 0 : 1)]);
            var c = part.ParentConstruction;
            Say($"BUILD {what}: part {part.ID} buildable={c.IsBuildableBy(Me)} selectable={c.IsSelectableBy(Me)} {Counts()}");
            if (!c.IsBuildableBy(Me)) return; // what the builder tool checks before anything else
            Selection.SelectPart(part, SelectMode.ClearAdd, false);
            Selection.RequestBeginMove(part, part.Points.GetPointGrid(0), new Vector3(0, 0, 0), PartSelection.MoveMode.Selection, InvokedBy.Player);
            if (Selection.PivotPart == null) { Log.Error("[TEST] the part did not start moving"); return; }
            var home = Selection.PivotPosition;
            _moving[what] = (part.ID, home);
            Selection.SetPivotPosition(new Vector3(home.x, home.y + 1.5f, home.z), true);
        }

        private static void Back(string what)
        {
            if (!_moving.TryGetValue(what, out var m)) return;
            var p = PartOf(m.part).transform.position;
            Say($"BUILD {what} away: height {p.y.ToString("0.00", CultureInfo.InvariantCulture)} {Counts()}");
            Selection.SetPivotPosition(m.home, true);
        }

        private static void Attach(string what)
        {
            if (!_moving.TryGetValue(what, out _)) return;
            Selection.EndMove(true);
            Say($"BUILD {what} attached again: {Counts()}");
        }

        private static List<Step> ScriptH()
        {
            var l = new List<Step> { new Step { At = Host ? 1 : 1.5, Name = "spawn", Run = () => Spawn("Wooden Palette", 0, Host ? 6 : -6) } ,
                new Step { At = 3.5, Name = "list", Run = () => { List(false); List(true); } } };
            if (Host)
            {
                l.Add(new Step { At = 4.2, Name = "take apart", Run = () => { foreach (var g in new[] { false, true }) Att.DeleteAllConstructionAttachments(Me, InvokedBy.Player, Palette(g).Id); } });
            }
            double at = 6;
            foreach (var (what, who, ofGuest) in new[] { ("host on own", "host", false), ("guest on own", "guest", true), ("guest on host's", "guest", false), ("host on guest's", "host", true) })
            {
                if (who == Role)
                {
                    l.Add(new Step { At = at, Name = "take off", Run = () => Take(what, ofGuest) });
                    l.Add(new Step { At = at + 1.5, Name = "bring back", Run = () => Back(what) });
                    l.Add(new Step { At = at + 3, Name = "attach", Run = () => { Attach(what); Selection.DeselectAll(); } });
                }
                at += 4.5;
            }
            // a single part from the part list, as opposed to a whole construction
            l.Add(new Step { At = at + (Host ? 0.5 : 1.5), Name = "spawn one part", Run = () => { Say("BUILD before one part: " + Counts()); Game.Populate.OnSpawnPart(PartOf(_loose[!Host][0]).AssetGUID); } });
            l.Add(new Step { At = at + 4, Name = "result", Run = () => Say("BUILD end: " + Counts()) });
            l.Add(new Step { At = at + 4.5, Name = "end", Run = ReportPaint });
            return l.OrderBy(s => s.At).ToList();
        }

        // ---- g: a guest grabs and shoves what the host simulates, both players reset, a passenger, a guest leaving their seat empty

        private static GrabberTool Grabber => Game.LocalPlayer.GetComponentInChildren<GrabberTool>(true);

        private static void Where(string what)
        {
            var p = VehicleAt(HostZ).Construction.Position;
            var me = Game.LocalPlayer.transform.position;
            var ci = CultureInfo.InvariantCulture;
            Say($"WHERE {what}: kart {p.x.ToString("0.00", ci)} {p.y.ToString("0.00", ci)} {p.z.ToString("0.00", ci)}  me {me.x.ToString("0.00", ci)} {me.y.ToString("0.00", ci)} {me.z.ToString("0.00", ci)} locked={Game.LocalPlayer.IsLocked}");
        }

        private static bool SeatTaken(float z) => SeatOf(VehicleAt(z)).IsActivated;

        private static List<Step> ScriptG()
        {
            var l = Host
                ? new List<Step>
                {
                    new Step { At = 1, Name = "spawn", Run = () => Spawn("Go-kart", 0, HostZ) },
                    new Step { At = 3, Name = "unfreeze", Run = () => Ops.OnToggleConstructionsFrozen(Ids(VehicleAt(HostZ).Id)) },
                    new Step { At = 14, Name = "host sits", Run = () => UseSeat(VehicleAt(HostZ)) },
                    new Step { At = 15, Name = "seat", Run = () => Say("SEAT host sat: locked=" + Game.LocalPlayer.IsLocked) },
                    new Step { At = 18, Name = "host reset", Run = PlayerReset.Run },
                }
                : new List<Step>
                {
                    new Step { At = 4, Name = "take the grabber", Run = () => Game.LocalPlayer.OnSetActiveTool(Grabber.ID) },
                    new Step { At = 5, Name = "grab", Run = () => { var t = VehicleAt(HostZ); LookAt(t.Construction.Position); float s = Grabber.grabStrengthVar.Value; var part = t.Construction.Parts[0];
                        float distance = (float)Math.Sqrt(Pose3.SqrLength(Pose3.Sub(part.transform.position, Game.LocalPlayer.Aim.transform.position)));
                        Say("grab at " + distance); Grabber.BeginGrab(part, new Vector3(0, 0, 0), distance, s, s);
                        Grabber.isGrabbing = false; // no mouse button is held during the tests: the game would release at once
                        } },
                    new Step { At = 6.5, Name = "lift", Run = () => { Game.LocalPlayer.GetYawPitch(out float yaw, out float pitch); Say("pitch " + pitch); Game.LocalPlayer.SetYawPitch(yaw, pitch - 15); } },
                    new Step { At = 10, Name = "release", Run = () => { Grabber.isGrabbing = true; Grabber.EndGrab(); } },
                    new Step { At = 16, Name = "take a taken seat", Run = () => UseSeat(VehicleAt(HostZ)) },
                    new Step { At = 17, Name = "seat", Run = () => Say("SEAT guest on a taken seat: locked=" + Game.LocalPlayer.IsLocked + " (False expected)") },
                    new Step { At = 20, Name = "guest sits", Run = () => UseSeat(VehicleAt(HostZ)) },
                    new Step { At = 21, Name = "seat", Run = () => Say("SEAT guest after the host left: locked=" + Game.LocalPlayer.IsLocked + " (True expected)") },
                    new Step { At = 22, Name = "guest reset", Run = PlayerReset.Run },
                };
            foreach (var s in new[] { 4.5, 6.2, 8, 9.5, 13, 16.5, 19, 21.5, 23.5 }) l.Add(new Step { At = s, Name = "where", Run = () => Where("t" + s.ToString(CultureInfo.InvariantCulture)) });
            l.Add(new Step { At = 25, Name = "seat", Run = () => Say("SEAT at the end: taken=" + SeatTaken(HostZ) + " (False expected)") });
            l.Add(new Step { At = 25.5, Name = "end", Run = ReportPaint });
            return l.OrderBy(s => s.At).ToList();
        }

        // ---- f: who can sit, drive and get out, through the same calls as the keys of the game

        private static ConstructionTrack VehicleAt(float z) =>
            Session.Current.World.Tracks.Values.Where(t => !t.IsCharacter && (t.Id >= 7000) == (z == GuestZ) && t.Controls.Count > 0).OrderByDescending(t => t.PartCount).First();

        private static void UseSeat(ConstructionTrack t)
        {
            var part = SeatOf(t).Part;
            Game.Populate.partBehaviourOperations.ToggleActivated(new IPart(part.Pointer));
        }

        private static List<ControlAnalogBehaviour> Controls(ConstructionTrack t)
        {
            var r = new List<ControlAnalogBehaviour>();
            foreach (var p in t.Construction.Parts)
                foreach (var c in p.GetComponentsInChildren<ControlAnalogBehaviour>(true)) r.Add(c);
            return r;
        }

        private static Vector3 _from;

        private static void Check(string what, float z, bool drive)
        {
            var t = VehicleAt(z);
            var controls = Controls(t);
            var locker = Game.LocalPlayer.GetComponentInChildren<PlayerLocker>(true);
            _from = t.Construction.Position;
            Say($"CHECK {what}: seated={locker.IsLocked} controls={controls.Count(c => c.IsLocalPlayerControlling)}/{controls.Count} owner={t.Owner} frozen={t.Construction.IsFrozen}");
            if (!drive) return;
            foreach (var c in controls) if (c.IsLocalPlayerControlling) c.SetControlValue(1f);
        }

        private static void Moved(string what, float z)
        {
            var d = Pose3.Sub(VehicleAt(z).Construction.Position, _from);
            Say($"MOVED {what}: {Math.Sqrt(Pose3.SqrLength(d)).ToString("0.00", CultureInfo.InvariantCulture)} m");
            foreach (var c in Controls(VehicleAt(z))) if (c.IsLocalPlayerControlling) c.SetControlValue(0f);
        }

        private static void Out(string what, float z)
        {
            var locker = Game.LocalPlayer.GetComponentInChildren<PlayerLocker>(true);
            if (locker.IsLocked) Game.Populate.partBehaviourOperations.ToggleActivated(new IPart(locker.LockedTo.Pointer));
            Say($"OUT {what}: seated={locker.IsLocked} (False expected)");
        }

        private const float HostZ = 10, GuestZ = -10;

        private static List<Step> ScriptF()
        {
            float mine = Host ? HostZ : GuestZ, theirs = Host ? GuestZ : HostZ;
            string me = Host ? "host" : "guest";
            var l = new List<Step>
            {
                new Step { At = 1, Name = "spawn", Run = () => Spawn("Go-kart", 0, mine) },
                new Step { At = 3, Name = "unfreeze", Run = () => Ops.OnToggleConstructionsFrozen(Ids(VehicleAt(mine).Id)) },
            };
            // each one in their own vehicle, then in the one of the other
            double at = 5;
            foreach (var (where, z) in new[] { ("own", mine), ("other", theirs) })
            {
                string what = me + " in " + where;
                l.Add(new Step { At = at, Name = "sit", Run = () => UseSeat(VehicleAt(z)) });
                l.Add(new Step { At = at + 1.5, Name = "drive", Run = () => Check(what, z, true) });
                l.Add(new Step { At = at + 4, Name = "stop", Run = () => Moved(what, z) });
                l.Add(new Step { At = at + 4.5, Name = "get out", Run = () => Out(what, z) });
                at += 7;
            }
            // a guest standing right inside the vehicle the host drives must not jam it
            if (Host)
            {
                l.Add(new Step { At = at + 1, Name = "sit", Run = () => UseSeat(VehicleAt(HostZ)) });
                l.Add(new Step { At = at + 2.5, Name = "drive", Run = () => Check("host with a guest in the way", HostZ, true) });
                l.Add(new Step { At = at + 4.5, Name = "stop", Run = () => Moved("host with a guest in the way", HostZ) });
            }
            else l.Add(new Step { At = at + 1.5, Name = "stand in the way", Run = () => Game.LocalPlayer.transform.position = VehicleAt(HostZ).Construction.Position });
            at += 5.5;
            l.Add(new Step { At = at, Name = "end", Run = ReportPaint });
            return l;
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
            WatchVehicle();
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
                  .Append(',').Append(pose.P.x.ToString("0.000", ci)).Append(',').Append(pose.P.y.ToString("0.000", ci)).Append(',').Append(pose.P.z.ToString("0.000", ci)).Append(',').Append(t.Construction.mass.ToString("0.00", ci)).Append(',').Append(s.World.ShapeOf(t).ToString("0.000", ci)).Append('|');
            }
            Log.Info($"[DUMP] {tick} rpc={s.Rpc.Sent}/{s.Rpc.Applied}/{s.Rpc.Missing} fix={s.Repairs},out={s.BytesOut / 1024}k,st={s.StatesIn}/{s.SamplesIn}/{s.SamplesRefused},mv={s.World.Moved}/{s.World.FixedTicks},ts={Time.timeScale.ToString("0.0", ci)} {sb}");
        }
    }
}
#endif
