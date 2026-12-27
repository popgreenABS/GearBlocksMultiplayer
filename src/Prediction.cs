using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GearBlocksMultiplayer
{
    /// <summary>
    /// The vehicle a guest drives is also simulated on their machine, so that it reacts at once. The host remains the reference:
    /// its poses, which are old by a round trip, are compared with where the vehicle was here at that time, and the difference
    /// is absorbed little by little. The vehicle is moved as a whole, so its own mechanisms are never disturbed.
    /// </summary>
    internal sealed class Prediction
    {
        private const int HistorySize = 512;
        private const float PositionTime = 0.18f, VelocityTime = 0.25f;     // seconds to absorb most of a difference
        private const float IgnoredDistance = 0.006f, IgnoredAngle = 2e-6f; // smaller ones would only make it tremble
        private const float LostDistance = 3f, LostAngle = 0.06f;           // about 40 degrees
        private const float BrokenDistance = 0.3f;
        private const double BrokenTime = 0.7, RestTime = 15, FailurePeriod = 10;
        private const int MaxFailures = 5;
        /// <summary>Beyond this, simulating the machine twice would cost too much.</summary>
        public const int MaxComposites = 150;

        private struct Moment
        {
            public double Time;
            public Pose3 Pose;
            public Vector3 Velocity;
            // Corrections applied since the beginning, up to that moment
            public Vector3 Moved, Pushed;
            public Quaternion Turned;
        }

        private readonly ConstructionTrack _t;
        private readonly Moment[] _history = new Moment[HistorySize];
        private int _next, _count;
        private CompositeTrack _main;
        private Vector3 _moved, _pushed;
        private Quaternion _turned = new Quaternion(0, 0, 0, 1);
        private Vector3 _toMove, _toPush;
        private Quaternion _toTurn = new Quaternion(0, 0, 0, 1);
        private double _brokenSince = double.MaxValue;
        private readonly List<double> _failures = new List<double>();

        public int Corrections, Repairs;
        public float Gap;
        public bool Failed { get; private set; }
        public double RetryAt { get; private set; }

        private Prediction(ConstructionTrack t) { _t = t; }

        /// <summary>Null as long as the host has not said how fast each part goes.</summary>
        public static Prediction Begin(ConstructionTrack t)
        {
            if (t.Composites.Count == 0 || t.Composites.Count > MaxComposites || t.Composites.Any(c => !c.HasVelocity)) return null;
            var p = new Prediction(t);
            p.ChooseMain();
            foreach (var c in t.Composites) p.Release(c);
            return p;
        }

        private void ChooseMain() => _main = _t.Composites.OrderByDescending(c => c.Composite.NumParts).ThenBy(c => c.Key).First();

        private void Release(CompositeTrack c)
        {
            c.Composite.UpdateIsKinematic(false);
            if (c.Body.isKinematic) return; // pinned by the game
            c.Body.linearVelocity = c.HostVelocity;
            c.Body.angularVelocity = c.HostAngular;
        }

        /// <summary>The parts have been regrouped: false if the prediction cannot go on.</summary>
        public bool Follows() => _main != null && _t.ByKey.TryGetValue(_main.Key, out var c) && c == _main;

        public void End()
        {
            foreach (var c in _t.Composites) { c.Body.isKinematic = true; c.HasApplied = false; }
        }

        // ------------------------------------------------------------------ every physics step

        public void Step()
        {
            float dt = Time.fixedDeltaTime;
            Correct(1 - (float)Math.Exp(-dt / PositionTime), 1 - (float)Math.Exp(-dt / VelocityTime));
            _history[_next] = new Moment
            {
                Time = Session.Now, Pose = BodyPose(_main), Velocity = _main.Body.linearVelocity, Moved = _moved, Pushed = _pushed, Turned = _turned
            };
            _next = (_next + 1) % HistorySize;
            if (_count < HistorySize) _count++;
        }

        private static Pose3 BodyPose(CompositeTrack c) => new Pose3(c.Body.position, c.Body.rotation);

        private void Correct(float positionShare, float velocityShare)
        {
            var move = Scale(_toMove, positionShare);
            var push = Scale(_toPush, velocityShare);
            var turn = Pose3.Lerp(new Pose3(default, new Quaternion(0, 0, 0, 1)), new Pose3(default, _toTurn), positionShare).R;
            bool still = Pose3.SqrLength(_toMove) == 0 && Pose3.SqrLength(_toPush) == 0 && Pose3.AngleError(_toTurn, new Quaternion(0, 0, 0, 1)) < 1e-9f;
            if (still) return;

            _toMove = Pose3.Sub(_toMove, move);
            _toPush = Pose3.Sub(_toPush, push);
            _toTurn = Pose3.Normalize(Pose3.Mul(_toTurn, Pose3.Conj(turn)));
            _moved = Pose3.Add(_moved, move);
            _pushed = Pose3.Add(_pushed, push);
            _turned = Pose3.Normalize(Pose3.Mul(turn, _turned));

            var pivot = _main.Body.position;
            foreach (var c in _t.Composites)
            {
                if (c.Body.isKinematic) continue;
                var p = BodyPose(c);
                c.Body.position = Pose3.Add(Pose3.Add(pivot, Pose3.Rotate(turn, Pose3.Sub(p.P, pivot))), move);
                c.Body.rotation = Pose3.Normalize(Pose3.Mul(turn, p.R));
                c.Body.linearVelocity = Pose3.Add(Pose3.Rotate(turn, c.Body.linearVelocity), push);
                c.Body.angularVelocity = Pose3.Rotate(turn, c.Body.angularVelocity);
            }
        }

        private static Vector3 Scale(Vector3 v, float f) => new Vector3(v.x * f, v.y * f, v.z * f);

        // ------------------------------------------------------------------ what the host says

        /// <param name="then">When, on this machine's clock, the vehicle was given the controls the host is showing the effect of.</param>
        public void OnHostPose(double then)
        {
            if (!_main.Latest(out var host) || !Find(then, out var here)) return;
            var target = Pose3.ParentOf(host.Pose, _main.KeyLocal);

            // Where it was here, had the corrections made since then already been made
            var position = Pose3.Add(here.Pose.P, Pose3.Sub(_moved, here.Moved));
            var rotation = Pose3.Normalize(Pose3.Mul(Pose3.Mul(_turned, Pose3.Conj(here.Turned)), here.Pose.R));
            var velocity = Pose3.Add(here.Velocity, Pose3.Sub(_pushed, here.Pushed));

            var move = Pose3.Sub(target.P, position);
            var turn = Pose3.Normalize(Pose3.Mul(target.R, Pose3.Conj(rotation)));
            float angle = Pose3.AngleError(target.R, rotation);
            Gap = (float)Math.Sqrt(Pose3.SqrLength(move));
            Corrections++;

            if (Gap > LostDistance || angle > LostAngle)
            {
#if AUTOTEST
                Log.Info($"[RPC] lost: gap {Gap:0.00} m, angle {angle:0.0000}, history {_count}, then {Session.Now - then:0.000} s ago, found {Session.Now - here.Time:0.000} s ago");
#endif
                Repair(true);
                return;
            }
            bool near = Gap < IgnoredDistance;
            _toMove = near ? default : move;
            _toTurn = angle < IgnoredAngle ? new Quaternion(0, 0, 0, 1) : turn;
            _toPush = near ? default : Pose3.Sub(_main.HostVelocity, velocity);
            CheckMechanisms(target);
        }

        private bool Find(double time, out Moment m)
        {
            m = default;
            if (_count == 0) return false;
            for (int i = 1; i <= _count; i++)
            {
                var h = _history[(_next - i + HistorySize) % HistorySize];
                if (h.Time > time) { m = h; continue; }
                m = h;
                return true;
            }
            return false; // from before the prediction
        }

        /// <summary>An arm, a wheel or a trailer which is not at all where the host has it: something happened there and not here.</summary>
        private void CheckMechanisms(Pose3 hostMain)
        {
            var main = BodyPose(_main);
            bool broken = false;
            foreach (var c in _t.Composites)
            {
                if (c == _main || !c.Latest(out var s)) continue;
                // Compare the centres of mass: the origin of a wheel can be far from it, and then turns around it.
                var body = BodyPose(c);
                var centre = body.Relative(new Pose3(c.Body.worldCenterOfMass, body.R));
                var there = hostMain.Relative(Pose3.ParentOf(s.Pose, c.KeyLocal).Transform(centre)).P;
                var here = main.Relative(body.Transform(centre)).P;
                if (Pose3.SqrLength(Pose3.Sub(there, here)) > BrokenDistance * BrokenDistance)
                {
                    broken = true;
#if AUTOTEST
                    if (_brokenSince != double.MaxValue && Session.Now - _brokenSince > BrokenTime) Log.Info($"[RPC] broken: {c.Key} is {Math.Sqrt(Pose3.SqrLength(Pose3.Sub(there, here))):0.00} m away, host {there.x:0.00} {there.y:0.00} {there.z:0.00} here {here.x:0.00} {here.y:0.00} {here.z:0.00} main {_main.Key} kinematic {c.Body.isKinematic}");
#endif
                    break;
                }
            }
            if (!broken) { _brokenSince = double.MaxValue; return; }
            if (_brokenSince == double.MaxValue) _brokenSince = Session.Now;
            else if (Session.Now - _brokenSince > BrokenTime) Repair(false);
        }

        /// <summary>Puts everything back as the host has it, at once. Too often, and the prediction gives up for a while.</summary>
        private void Repair(bool everywhere)
        {
            Repairs++;
            _brokenSince = double.MaxValue;
            _toMove = _toPush = default;
            _toTurn = new Quaternion(0, 0, 0, 1);
            _count = 0;

            _main.Latest(out var h);
            var hostMain = Pose3.ParentOf(h.Pose, _main.KeyLocal);
            var newMain = everywhere ? hostMain : BodyPose(_main);
            foreach (var c in _t.Composites)
            {
                if (!c.Latest(out var s)) continue;
                var target = newMain.Transform(hostMain.Relative(Pose3.ParentOf(s.Pose, c.KeyLocal)));
                c.Transform.SetPositionAndRotation(target.P, target.R);
                if (c.Body.isKinematic) continue;
                c.Body.position = target.P;
                c.Body.rotation = target.R;
                c.Body.linearVelocity = c.HostVelocity;
                c.Body.angularVelocity = c.HostAngular;
            }

            double now = Session.Now;
            _failures.RemoveAll(t => now - t > FailurePeriod);
            _failures.Add(now);
            if (_failures.Count < MaxFailures) return;
            Failed = true;
            RetryAt = now + RestTime;
            Log.Info("Prediction paused for construction " + _t.Id + ": it does not behave here as it does for the host.");
        }
    }
}
