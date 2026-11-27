using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppActiveRagdoll;
using Il2CppDinoFracture;
using Il2CppHurricaneVR.Framework.Core.Grabbers;
using Il2CppHurricaneVR.Framework.Core.HandPoser;
using Il2CppHexabodyVR.PlayerController;
using Il2CppHurricaneVR.Framework.Shared;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: MelonInfo(typeof(Telekinesis.Core), "Telekinesis", "0.1.0", "coope", null)]
[assembly: MelonGame("Kubunautilus", "BrutalistickVR")]

namespace Telekinesis
{
    public class Core : MelonMod
    {
        private const string LogPath = @"D:\BrutalistickVrWork\Probe\telekinesis.log";

        private sealed class Flying
        {
            public StickHealth enemy;
            public Rigidbody rb;
            public Rigidbody[] rbs;
            public float life;
        }

        private sealed class Hold
        {
            public bool active;
            public StickHealth enemy;
            public Rigidbody[] rbs;
            public Vector3[] offsets;
            public List<Collider> cols = new List<Collider>();
            public List<GameObject> bubbles = new List<GameObject>();
            public Material bubbleMat;
            public float releaseTimer;
        }

        private MelonPreferences_Category _cfg;
        private MelonPreferences_Entry<bool> _enabled;
        private MelonPreferences_Entry<float> _range;
        private MelonPreferences_Entry<float> _distance;
        private MelonPreferences_Entry<float> _stiffness;
        private MelonPreferences_Entry<float> _throwForce;
        private MelonPreferences_Entry<bool> _stickDistance;


        private HVRHexaBodyInputs _inputs;
        private HVRHandGrabber _leftHand;
        private HVRHandGrabber _rightHand;
        private Camera _cam;
        private bool _wasGripLeft;
        private bool _wasGripRight;
        private bool _wasTriggerLeft;
        private bool _wasTriggerRight;
        private bool _wasBLeft;
        private bool _wasBRight;

        private readonly Hold _left = new Hold();
        private readonly Hold _right = new Hold();
        private readonly List<Collider> _playerCols = new List<Collider>();
        private float _distLeft = -1f;
        private float _distRight = -1f;
        private Vector3 _lastOriginLeft;
        private Vector3 _lastOriginRight;
        private bool _hasLastLeft;
        private bool _hasLastRight;
        private Vector3 _aimOriginLeft;
        private Vector3 _aimDirLeft = Vector3.forward;
        private Quaternion _aimRotLeft = Quaternion.identity;
        private Vector3 _aimOriginRight;
        private Vector3 _aimDirRight = Vector3.forward;
        private Quaternion _aimRotRight = Quaternion.identity;
        private bool _crouchOff;
        private bool _canCrouchSaved;
        private readonly List<Flying> _flying = new List<Flying>();
        private bool _grabReady;
        private bool _throwReady;

        public override void OnInitializeMelon()
        {
            _cfg = MelonPreferences.CreateCategory("Telekinesis", "Telekinesis");
            _enabled = _cfg.CreateEntry("Enabled", true, "Включить телекинез");
            _range = _cfg.CreateEntry("Range", 14f, "Дальность захвата");
            _distance = _cfg.CreateEntry("HoldDistance", 1.4f, "Расстояние удержания");
            _stiffness = _cfg.CreateEntry("Stiffness", 14f, "Жёсткость удержания");
            _throwForce = _cfg.CreateEntry("ThrowForce", 26f, "Сила броска");
            _stickDistance = _cfg.CreateEntry("StickDistance", true, "Стик меняет дистанцию");

            _cfg.SaveToFile(false);

            var dir = Path.Combine(Application.dataPath, "..", "Mods", "Telekinesis");
            Directory.CreateDirectory(dir);

            _grabReady = LoadSound(dir, "grab.wav", "tele_grab");
            _throwReady = LoadSound(dir, "throw.wav", "tele_throw");
            Write("init grab=" + _grabReady + " throw=" + _throwReady);
        }

        private bool LoadSound(string dir, string file, string alias)
        {
            var path = Path.Combine(dir, file);
            if (!File.Exists(path)) return false;
            var ok = Mci.Open(alias, path, 0.9f);
            if (!ok) Write("sound open failed " + file + " " + Mci.LastError);
            return ok;
        }

        public override void OnApplicationQuit()
        {
            if (_crouchOff)
            {
                try
                {
                    var baseInputs = (HexaBodyInputsBase)_inputs;
                    baseInputs.CanCrouch = _canCrouchSaved;
                }
                catch { }
            }
            Mci.Close("tele_grab");
            Mci.Close("tele_throw");
        }

        public override void OnUpdate()
        {
            if (!_enabled.Value) return;
            FindPlayer();
            if (_inputs == null) return;
            if (_playerCols.Count == 0) CachePlayerCols();

            var leftCtrl = _inputs.LeftController;
            var rightCtrl = _inputs.RightController;

            var gripLeft = Button(leftCtrl, true);
            var gripRight = Button(rightCtrl, true);
            var trigLeft = Button(leftCtrl, false);
            var trigRight = Button(rightCtrl, false);

            Aim(true, out _aimOriginLeft, out _aimDirLeft, out _aimRotLeft);
            Aim(false, out _aimOriginRight, out _aimDirRight, out _aimRotRight);

            if (gripLeft && !_wasGripLeft && !trigLeft && !_wasTriggerLeft && HandFree(_leftHand))
            {
                _left.releaseTimer = 0f;
                TryGrab(true);
            }
            if (gripRight && !_wasGripRight && !trigRight && !_wasTriggerRight && HandFree(_rightHand))
            {
                _right.releaseTimer = 0f;
                TryGrab(false);
            }
            if (!gripLeft && _wasGripLeft && _left.active) _left.releaseTimer = 0.5f;
            if (!gripRight && _wasGripRight && _right.active) _right.releaseTimer = 0.5f;

            if (trigLeft && !_wasTriggerLeft && _left.active) Launch(true, leftCtrl);
            if (trigRight && !_wasTriggerRight && _right.active) Launch(false, rightCtrl);

            var bLeft = BButton(leftCtrl);
            var bRight = BButton(rightCtrl);
            if (bLeft && !_wasBLeft && _left.active) Crush(true);
            if (bRight && !_wasBRight && _right.active) Crush(false);
            _wasBLeft = bLeft;
            _wasBRight = bRight;

            TickRelease(_left, true);
            TickRelease(_right, false);

            if (_left.active) UpdateDistance(true, leftCtrl);
            if (_right.active) UpdateDistance(false, rightCtrl);

            UpdateCrouch(_left.active || _right.active);
            UpdateFlying();

            _wasGripLeft = gripLeft;
            _wasGripRight = gripRight;
            _wasTriggerLeft = trigLeft;
            _wasTriggerRight = trigRight;

        }

        public override void OnFixedUpdate()
        {
            if (!_enabled.Value) return;
            HoldFixed(_left, true);
            HoldFixed(_right, false);
        }

        private void TickRelease(Hold state, bool left)
        {
            if (!state.active || state.releaseTimer <= 0f) return;
            state.releaseTimer -= Time.deltaTime;
            if (state.releaseTimer <= 0f) Drop(left, false);
        }

        private static bool BButton(HVRController c)
        {
            if (c == null) return false;
            try
            {
                if ((int)c.ControllerType == 3)
                    return c.TrackpadButtonState.Active || c.MenuButtonState.Active;
            }
            catch { }
            try { return c.SecondaryButtonState.Active; } catch { return false; }
        }

        private void Crush(bool left)
        {
            var state = State(left);
            if (!state.active || state.enemy == null) return;

            var center = state.enemy.upperChest != null
                ? state.enemy.upperChest.transform.position
                : state.enemy.transform.position;

            var slicers = state.enemy.GetComponentsInChildren<SliceOnInputCustom>(true);
            var count = 0;
            if (slicers != null)
            {
                for (var i = 0; i < slicers.Length && count < 10; i++)
                {
                    var s = slicers[i];
                    if (s == null) continue;
                    try
                    {
                        var joints = s.GetComponentInParent<TransferJointsOnFractureCustom>();
                        if (joints != null) joints.DistanceTolerance = 0f;
                        s.ForceFracture();
                        count++;
                    }
                    catch { }
                }
            }

            var name = state.enemy.gameObject.name;
            BloodBurst(center);
            Restore(state);
            Clear(state);

            if (_throwReady) Mci.Play("tele_throw");
            Write("crush " + name + " parts=" + count);
        }

        private static void BloodBurst(Vector3 center)
        {
            try
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;

                for (var i = 0; i < 14; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.Destroy(go.GetComponent<Collider>());
                    var mat = new Material(shader);
                    mat.color = new Color(0.45f, 0.01f, 0.01f, 0.85f);
                    go.GetComponent<Renderer>().material = mat;
                    go.transform.position = center + UnityEngine.Random.insideUnitSphere * 0.2f;
                    go.transform.localScale = new Vector3(0.012f, UnityEngine.Random.Range(0.08f, 0.26f), 0.012f);
                    go.transform.rotation = UnityEngine.Random.rotation;
                    MelonCoroutines.Start(FadeBlood(go, mat, 0.7f));
                }
            }
            catch { }
        }

        private static IEnumerator FadeBlood(GameObject go, Material mat, float dur)
        {
            var t = 0f;
            while (go != null && t < dur)
            {
                t += Time.unscaledDeltaTime;
                var k = Mathf.Clamp01(t / dur);
                var c = mat.color;
                c.a = 0.85f * (1f - k);
                mat.color = c;
                yield return null;
            }
            if (go != null) Object.Destroy(go);
        }

        private void UpdateCrouch(bool holding)
        {
            if (_inputs == null) return;

            try
            {
                var baseInputs = (HexaBodyInputsBase)_inputs;
                if (holding && !_crouchOff)
                {
                    _canCrouchSaved = baseInputs.CanCrouch;
                    baseInputs.CanCrouch = false;
                    _crouchOff = true;
                }
                else if (!holding && _crouchOff)
                {
                    baseInputs.CanCrouch = _canCrouchSaved;
                    _crouchOff = false;
                }
            }
            catch { }
        }

        private void UpdateFlying()
        {
            if (_flying.Count == 0) return;

            for (var i = _flying.Count - 1; i >= 0; i--)
            {
                var f = _flying[i];
                if (f == null || f.enemy == null || f.rb == null)
                {
                    _flying.RemoveAt(i);
                    continue;
                }

                f.life -= Time.deltaTime;
                if (f.life <= 0f)
                {
                    _flying.RemoveAt(i);
                    continue;
                }

                var speed = f.rb.velocity.magnitude;
                if (speed < 8f) continue;

                var dir = f.rb.velocity / speed;
                RaycastHit hit;
                if (!Physics.Raycast(f.rb.position, dir, out hit, 0.6f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (hit.collider == null) continue;
                if (hit.collider.GetComponentInParent<StickHealth>() == f.enemy) continue;

                var n = hit.collider.name == null ? "" : hit.collider.name;
                if (n.Contains("Player") || n.Contains("Hand")) continue;

                var dmg = Mathf.Clamp(speed * 12f, 120f, 700f);
                try
                {
                    f.enemy.ReceivedGeneralDamage(dmg, StickHealth.DamageType.Blunt, "torso", null);
                    Write("slam " + f.enemy.gameObject.name + " dmg=" + dmg.ToString("F0"));
                }
                catch (Exception e)
                {
                    Write("slam failed " + e.Message);
                }

                if (f.rbs != null)
                {
                    var bounce = Vector3.Reflect(f.rb.velocity, hit.normal) * 0.35f + hit.normal * 3f;
                    for (var j = 0; j < f.rbs.Length; j++)
                    {
                        var rb = f.rbs[j];
                        if (rb == null) continue;
                        rb.velocity = bounce;
                        rb.angularVelocity *= 0.15f;
                    }
                }

                _flying.RemoveAt(i);
            }
        }

        private static Vector2 Stick(HVRController c)
        {
            if (c == null) return Vector2.zero;
            try
            {
                if ((int)c.ControllerType == 3) return c.TrackpadAxis;
            }
            catch { }
            try { return c.JoystickAxis; } catch { return Vector2.zero; }
        }

        private void UpdateDistance(bool left, HVRController ctrl)
        {
            if (_stickDistance == null || !_stickDistance.Value) return;

            var axis = Stick(ctrl);
            if (Mathf.Abs(axis.y) < 0.15f) return;

            var d = left ? _distLeft : _distRight;
            if (d < 0f) d = HoldDistance();
            d = Mathf.Clamp(d + axis.y * 4f * Time.deltaTime, 0.6f, 8f);

            if (left) _distLeft = d;
            else _distRight = d;
        }

        private static bool Button(HVRController c, bool grip)
        {
            if (c == null) return false;
            try { return grip ? c.GripButtonState.Active : c.TriggerButtonState.Active; }
            catch { return false; }
        }

        private void FindPlayer()
        {
            if (_inputs == null)
            {
                try { _inputs = PlayerStaticReferences.hexaInputs; } catch { }
            }

            if (_leftHand != null && _rightHand != null) return;

            var hands = Object.FindObjectsOfType<HVRHandGrabber>();
            if (hands == null) return;

            for (var i = 0; i < hands.Length; i++)
            {
                var h = hands[i];
                if (h == null) continue;
                var n = h.name == null ? "" : h.name;
                if (_leftHand == null && n.Contains("LeftHand")) _leftHand = h;
                if (_rightHand == null && n.Contains("RightHand")) _rightHand = h;
            }

        }

        private static bool HandFree(HVRHandGrabber hand)
        {
            if (hand == null) return false;
            try
            {
                var a = hand.HeldObject;
                if (a != null && a.IsBeingHeld && a.gameObject.activeInHierarchy) return false;
            }
            catch { }

            try
            {
                var b = hand.GrabbedTarget;
                if (b != null && b.IsBeingHeld && b.gameObject.activeInHierarchy) return false;
            }
            catch { }

            return true;
        }

        private void CachePlayerCols()
        {
            var names = new[] { "PlayerUpperChest", "PlayerPelvis", "PlayerHexaPelvis", "LocoBall",
                                "Physics LeftHand", "Physics RightHand" };
            for (var i = 0; i < names.Length; i++)
            {
                var go = GameObject.Find(names[i]);
                if (go == null) continue;
                var col = go.GetComponent<Collider>();
                if (col != null && !_playerCols.Contains(col)) _playerCols.Add(col);
            }
        }

        private HVRHandGrabber Hand(bool left)
        {
            return left ? _leftHand : _rightHand;
        }

        private Hold State(bool left)
        {
            return left ? _left : _right;
        }

        private Camera GetCam()
        {
            if (_cam != null) return _cam;
            var cams = Camera.allCameras;
            if (cams == null) return null;
            for (var i = 0; i < cams.Length; i++)
            {
                if (cams[i] == null) continue;
                if (cams[i].stereoTargetEye == StereoTargetEyeMask.Both)
                {
                    _cam = cams[i];
                    break;
                }
            }
            if (_cam == null && cams.Length > 0) _cam = cams[0];
            return _cam;
        }

        private static bool TryFinger(HVRHandGrabber hand, out Vector3 tip, out Quaternion rot)
        {
            tip = Vector3.zero;
            rot = Quaternion.identity;
            if (hand == null) return false;

            try
            {
                var anim = hand.HandAnimator;
                if (anim == null) return false;

                var pose = anim.CurrentPose;
                if (pose == null) return false;

                var index = pose.Index;
                if (index == null) return false;

                var bones = index.Bones;
                if (bones == null || bones.Count == 0) return false;

                var last = bones[bones.Count - 1];
                if (last == null) return false;

                var handPos = hand.HandWorldPosition;
                var handRot = hand.HandWorldRotation;
                tip = handPos + handRot * last.Position;
                rot = handRot * last.Rotation;
                return true;
            }
            catch { return false; }
        }

        private void Aim(bool left, out Vector3 origin, out Vector3 dir, out Quaternion rot)
        {
            var hand = Hand(left);
            origin = hand != null ? hand.HandWorldPosition : Vector3.zero;

            var cam = GetCam();

            Vector3 fingerPos;
            Quaternion fingerRot;
            if (TryFinger(hand, out fingerPos, out fingerRot))
            {
                origin = fingerPos;
                rot = fingerRot;
                dir = -(rot * Vector3.forward);
            }
            else if (cam != null)
            {
                dir = cam.transform.forward;
                rot = cam.transform.rotation;
            }
            else
            {
                rot = Quaternion.identity;
                dir = Vector3.forward;
            }

            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
            dir.Normalize();
        }

        private static readonly HashSet<string> BodyNames = new HashSet<string>
        {
            "head", "jaw", "neck", "upperchest", "middlechest", "pelvis",
            "shoulder", "elbow", "hip", "knee", "foot", "arm", "leg", "thigh", "calf", "shin"
        };

        private static bool IsBodyPart(Rigidbody rb)
        {
            if (rb == null) return false;
            if (rb.GetComponentInParent<SliceableBodyPart>() != null) return true;

            var n = rb.name == null ? "" : rb.name.ToLowerInvariant();
            foreach (var name in BodyNames)
            {
                if (n.Contains(name)) return true;
            }
            return false;
        }

        private StickHealth PickEnemy(Vector3 origin, Vector3 dir)
        {
            StickHealth[] all;
            try { all = Object.FindObjectsOfType<StickHealth>(); }
            catch { return null; }
            if (all == null) return null;

            var range = Mathf.Max(4f, _range.Value);
            StickHealth best = null;
            var bestScore = float.MaxValue;

            for (var i = 0; i < all.Length; i++)
            {
                var e = all[i];
                if (e == null) continue;
                try { if (e.isDead) continue; } catch { continue; }
                if (e.gameObject == null || !e.gameObject.activeInHierarchy) continue;

                var aim = e.upperChest != null ? e.upperChest.transform.position : e.transform.position;
                var delta = aim - origin;
                var dist = delta.magnitude;
                if (dist < 0.5f || dist > range) continue;

                var angle = Vector3.Angle(dir, delta);
                if (angle > 45f) continue;

                var score = angle * 2f + dist;
                if (score >= bestScore) continue;
                bestScore = score;
                best = e;
            }

            return best;
        }

        private void TryGrab(bool left)
        {
            var state = State(left);
            if (state.active) return;

            var origin = left ? _aimOriginLeft : _aimOriginRight;
            var dir = left ? _aimDirLeft : _aimDirRight;
            var cam = GetCam();
            var enemy = cam != null ? PickEnemy(cam.transform.position, cam.transform.forward) : null;
            if (enemy == null) enemy = PickEnemy(origin, dir);
            if (enemy == null)
            {
                Write("grab miss " + (left ? "left" : "right"));
                return;
            }

            if ((_left.active && _left.enemy == enemy) || (_right.active && _right.enemy == enemy)) return;

            var allRbs = enemy.GetComponentsInChildren<Rigidbody>(true);
            if (allRbs == null || allRbs.Length == 0)
            {
                Write("grab no rigidbody");
                return;
            }

            var bodyRbs = new List<Rigidbody>();
            for (var i = 0; i < allRbs.Length; i++)
            {
                if (IsBodyPart(allRbs[i])) bodyRbs.Add(allRbs[i]);
            }

            var rbs = bodyRbs.Count > 0 ? bodyRbs.ToArray() : allRbs;
            var center = enemy.upperChest != null ? enemy.upperChest.transform.position : enemy.transform.position;
            var offsets = new Vector3[rbs.Length];
            for (var i = 0; i < rbs.Length; i++)
            {
                offsets[i] = rbs[i] == null ? Vector3.zero : rbs[i].position - center;
                if (rbs[i] != null)
                {
                    rbs[i].useGravity = false;
                    rbs[i].angularVelocity *= 0.2f;
                }
            }

            state.active = true;
            state.enemy = enemy;
            state.rbs = rbs;
            state.offsets = offsets;
            if (left)
            {
                _distLeft = HoldDistance();
                _hasLastLeft = false;
            }
            else
            {
                _distRight = HoldDistance();
                _hasLastRight = false;
            }

            state.cols.Clear();
            var enemyCols = enemy.GetComponentsInChildren<Collider>(true);
            if (enemyCols != null)
            {
                for (var i = 0; i < enemyCols.Length && i < 12; i++)
                {
                    if (enemyCols[i] == null) continue;
                    state.cols.Add(enemyCols[i]);
                    for (var j = 0; j < _playerCols.Count; j++)
                    {
                        try { Physics.IgnoreCollision(enemyCols[i], _playerCols[j], true); } catch { }
                    }
                }
            }

            CreateBubbles(state);

            if (_grabReady) Mci.Play("tele_grab");
            Write("grab " + (left ? "left" : "right") + " " + enemy.gameObject.name + " parts=" + rbs.Length);
        }

        private float HoldDistance()
        {
            return Mathf.Max(1.2f, _distance.Value);
        }

        private void CreateBubbles(Hold state)
        {
            try
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                state.bubbleMat = new Material(shader);
                state.bubbleMat.color = new Color(1f, 1f, 1f, 0.22f);

                for (var i = 0; i < 8; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.Destroy(go.GetComponent<Collider>());
                    go.GetComponent<Renderer>().material = state.bubbleMat;
                    go.transform.localScale = Vector3.one * 0.03f;
                    state.bubbles.Add(go);
                }
            }
            catch { }
        }

        private static void UpdateBubbles(Hold state, Vector3 center)
        {
            for (var i = 0; i < state.bubbles.Count; i++)
            {
                var b = state.bubbles[i];
                if (b == null) continue;

                var a = Time.time * 1.4f + i * 0.79f;
                var r = 0.22f + 0.08f * Mathf.Sin(Time.time * 2f + i);
                b.transform.position = center + new Vector3(
                    Mathf.Cos(a) * r,
                    Mathf.Sin(Time.time * 0.8f + i) * 0.28f,
                    Mathf.Sin(a) * r);

                var s = 0.018f + 0.012f * (1f + Mathf.Sin(Time.time * 3f + i)) * 0.5f;
                b.transform.localScale = Vector3.one * s;
            }
        }

        private void HoldFixed(Hold state, bool left)
        {
            if (!state.active || state.rbs == null) return;

            var origin = left ? _aimOriginLeft : _aimOriginRight;
            var dir = left ? _aimDirLeft : _aimDirRight;

            var d = left ? _distLeft : _distRight;
            if (d < 0f) d = HoldDistance();
            var holdPoint = origin + dir * d + Vector3.up * 0.15f;
            UpdateBubbles(state, holdPoint);
            var stiff = Mathf.Clamp(Mathf.Max(_stiffness.Value, 6f), 1f, 14f);

            var hasLast = left ? _hasLastLeft : _hasLastRight;
            var last = left ? _lastOriginLeft : _lastOriginRight;
            var handVel = hasLast ? (origin - last) / Mathf.Max(Time.fixedDeltaTime, 0.001f) : Vector3.zero;
            handVel = Vector3.ClampMagnitude(handVel, 5f);
            if (left) { _lastOriginLeft = origin; _hasLastLeft = true; }
            else { _lastOriginRight = origin; _hasLastRight = true; }

            var t = Time.time;
            for (var i = 0; i < state.rbs.Length; i++)
            {
                var rb = state.rbs[i];
                if (rb == null) continue;
                rb.useGravity = false;
                rb.detectCollisions = true;

                var sway = new Vector3(
                    Mathf.Sin(t * 2f + i * 0.7f) * 0.022f,
                    Mathf.Cos(t * 1.7f + i * 0.9f) * 0.028f,
                    Mathf.Sin(t * 1.3f + i * 0.5f) * 0.02f);
                var lag = -handVel * (0.025f + (i % 5) * 0.006f);
                lag = Vector3.ClampMagnitude(lag, 0.25f);

                var target = holdPoint + state.offsets[i] + sway + lag;
                var v = (target - rb.position) * stiff;
                rb.velocity = Vector3.ClampMagnitude(v, 18f);
                rb.angularVelocity = Vector3.zero;
            }
        }

        private void Drop(bool left, bool launched)
        {
            var state = State(left);
            if (!state.active) return;
            Restore(state);
            Clear(state);
            Write("drop " + (left ? "left" : "right") + " launched=" + launched);
        }

        private void Launch(bool left, HVRController ctrl)
        {
            var state = State(left);
            if (!state.active || state.rbs == null) return;

            var dir = left ? _aimDirLeft : _aimDirRight;

            var force = Mathf.Clamp(Mathf.Max(_throwForce.Value, 30f), 1f, 80f);
            var extra = Vector3.zero;
            if (ctrl != null)
            {
                try { extra = ctrl.Velocity; } catch { }
                extra = Vector3.ClampMagnitude(extra, 6f);
            }

            for (var i = 0; i < state.rbs.Length; i++)
            {
                var rb = state.rbs[i];
                if (rb == null) continue;
                rb.useGravity = true;
                rb.detectCollisions = true;
                rb.velocity = dir * force + extra * 0.5f + Vector3.up * 2f;
                rb.angularVelocity = Vector3.Cross(dir, Vector3.up) * 6f;
            }

            Rigidbody mainRb = null;
            for (var i = 0; i < state.rbs.Length; i++)
            {
                if (state.rbs[i] != null) { mainRb = state.rbs[i]; break; }
            }
            if (mainRb != null)
                _flying.Add(new Flying { enemy = state.enemy, rb = mainRb, rbs = state.rbs, life = 1.5f });

            if (_throwReady) Mci.Play("tele_throw");
            Write("launch " + (left ? "left" : "right") + " force=" + force);
            Clear(state);
        }

        private void Restore(Hold state)
        {
            if (state.rbs != null)
            {
                for (var i = 0; i < state.rbs.Length; i++)
                {
                    var rb = state.rbs[i];
                    if (rb == null) continue;
                    rb.useGravity = true;
                    rb.detectCollisions = true;
                }
            }

            for (var i = 0; i < state.cols.Count; i++)
            {
                if (state.cols[i] == null) continue;
                for (var j = 0; j < _playerCols.Count; j++)
                {
                    try { Physics.IgnoreCollision(state.cols[i], _playerCols[j], false); } catch { }
                }
            }
        }

        private static void Clear(Hold state)
        {
            state.active = false;
            state.enemy = null;
            state.rbs = null;
            state.offsets = null;
            state.cols.Clear();

            for (var i = 0; i < state.bubbles.Count; i++)
            {
                if (state.bubbles[i] != null)
                {
                    try { Object.Destroy(state.bubbles[i]); } catch { }
                }
            }
            state.bubbles.Clear();
            if (state.bubbleMat != null)
            {
                try { Object.Destroy(state.bubbleMat); } catch { }
            }
            state.bubbleMat = null;
            state.releaseTimer = 0f;
        }

        private static void Write(string s)
        {
            try { File.AppendAllText(LogPath, "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\n"); }
            catch { }
        }
    }
}
