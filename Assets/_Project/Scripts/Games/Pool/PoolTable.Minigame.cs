using BarOwner.Customers;
using BarOwner.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Games.Pool
{
    /// <summary>
    /// The pool minigame on this machine (camera, aiming, HUD). Shots:
    /// - Aim: low behind the white looking down the line, cue drawn back as you pull the mouse.
    /// - Follow: after the strike, a TV angle from the side that tracks the balls.
    /// - Watch: the other player's shot (over a customer's shoulder while they line it up, then the TV angle).
    /// - Over: a slow orbit round the table with the result.
    /// Controls: mouse aims (Shift for fine), scroll zooms, hold LMB and pull back for power, release to strike;
    /// mouse up/down tilts the camera when not drawing; Tab/RMB to step away; Q twice to concede.
    /// </summary>
    public partial class PoolTable
    {
        private enum View { None, Aim, Follow, Watch, Over }

        [Header("Minigame")]
        [SerializeField, Tooltip("Cue visual: tip at its origin, pointing along +Z.")] private Transform cueStick;
        [SerializeField] private LineRenderer aimLine;
        [SerializeField] private LineRenderer targetLine;
        [SerializeField] private float aimSensitivity = 0.11f;
        [SerializeField] private float drawSensitivity = 0.0035f;

        private View _view;
        private float _aimYaw;        // degrees, 0 = along the table's +x
        private float _pitch = 0.3f;  // 0 = low on the cloth, 1 = high
        private float _zoom = 0.4f;
        private bool _drawing;
        private float _draw;          // 0..1 power
        private float _strikeAt = -10f, _strikePower;
        private Vector2 _strikeDir;
        private float _concedeArmedUntil;
        private float _orbit;
        private bool _wasMyTurn;

        private Vector2 AimDirection => new(Mathf.Cos(_aimYaw * Mathf.Deg2Rad), Mathf.Sin(_aimYaw * Mathf.Deg2Rad));

        private void EnterMinigame()
        {
            if (!Minigame.Enter(this)) return;
            _view = View.Watch;
            _drawing = false;
            _draw = 0f;
            // Start aiming at the middle of the pack (or down the table on the break).
            Vector2 cue = LocalOf(balls[PoolRules.Cue].position);
            Vector2 to = new Vector2(PoolRules.FootSpotX, 0f) - cue;
            _aimYaw = Mathf.Atan2(to.y, to.x) * Mathf.Rad2Deg;
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(true);
        }

        private void LeaveMinigame()
        {
            Minigame.Exit(this);
            _view = View.None;
            ShowAimVisuals(false);
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(false);
        }

        private void MinigameUpdate()
        {
            // A nudge when it's your shot and you're off wandering.
            bool myTurn = IsMyTurn;
            if (myTurn && !_wasMyTurn && !Minigame.IsOwnedBy(this) && !IsPractice) PubAlerts.Raise(Loc.T("Your shot at the pool table!"), AlertKind.Info);
            _wasMyTurn = myTurn;

            UpdateStrikeVisual();
            UpdateNpcCue();
            if (!Minigame.IsOwnedBy(this)) return;
            if (_state.Value == PoolState.Idle || _state.Value == PoolState.Waiting) { LeaveMinigame(); return; }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool input = !GameMenus.AnyOpen && kb != null && mouse != null;
            if (input && (kb.tabKey.wasPressedThisFrame || (mouse.rightButton.wasPressedThisFrame && !_drawing))) { LeaveMinigame(); return; }
            if (input && kb.qKey.wasPressedThisFrame && LocalSide >= 0 && _state.Value == PoolState.Playing)
            {
                if (Time.unscaledTime < _concedeArmedUntil) ConcedeRpc();
                else { _concedeArmedUntil = Time.unscaledTime + 2f; PlayerHUD.ShowLocalMessage(IsPractice ? Loc.T("Press Q again to stop practising") : Loc.T("Press Q again to concede"), 2f); }
            }

            // Which shot are we on?
            View want = _state.Value == PoolState.Over ? View.Over
                : _moving.Value || Time.time - _strikeAt < 0.6f ? View.Follow
                : myTurn ? View.Aim : View.Watch;
            if (want != _view)
            {
                if (want == View.Over) _orbit = Vector3.SignedAngle(Vector3.forward, MinigameCamera.Instance.transform.position - Centre, Vector3.up);
                _view = want;
                _drawing = false;
                _draw = 0f;
            }

            switch (_view)
            {
                case View.Aim: UpdateAim(input ? mouse : null, kb); break;
                case View.Follow: ShotFollow(); break;
                case View.Watch: ShotWatch(); break;
                case View.Over: ShotOrbit(); break;
            }
            ShowAimVisuals(_view == View.Aim);
            UpdateHud();
        }

        // ---------------------------------------------------------------- aiming

        private void UpdateAim(Mouse mouse, Keyboard kb)
        {
            if (mouse != null)
            {
                Vector2 delta = mouse.delta.ReadValue();
                bool fine = kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
                if (mouse.leftButton.wasPressedThisFrame) { _drawing = true; _draw = 0f; }
                if (_drawing)
                {
                    // Pull the mouse back (down) to draw the cue; push forward to ease off.
                    _draw = Mathf.Clamp01(_draw - delta.y * drawSensitivity);
                    _aimYaw -= delta.x * aimSensitivity * 0.15f; // a little steering while drawing
                    if (mouse.leftButton.wasReleasedThisFrame)
                    {
                        _drawing = false;
                        if (_draw > 0.03f)
                        {
                            ShootRpc(AimDirection, _draw);
                            _strikeAt = Time.time;
                            _strikeDir = AimDirection;
                            _strikePower = _draw;
                        }
                        _draw = 0f;
                    }
                }
                else
                {
                    _aimYaw -= delta.x * aimSensitivity * (fine ? 0.18f : 1f);
                    _pitch = Mathf.Clamp01(_pitch + delta.y * 0.004f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f) _zoom = Mathf.Clamp01(_zoom - Mathf.Sign(scroll) * 0.08f);
            }

            Vector3 cue = BallWorld(PoolRules.Cue);
            Vector3 dir = WorldDirection(AimDirection);
            float dist = Mathf.Lerp(0.55f, 1.6f, _zoom) + _draw * 0.15f;
            float height = Mathf.Lerp(0.1f, 0.95f, _pitch);
            Vector3 pos = cue - dir * dist + Vector3.up * height;
            Vector3 look = cue + dir * Mathf.Lerp(0.45f, 1.1f, _pitch);
            MinigameCamera.Instance.Shot(pos, look, Mathf.Lerp(46f, 54f, _zoom), 14f);

            if (cueStick != null)
            {
                Vector3 tip = cue - dir * (PoolRules.BallRadius + 0.015f + _draw * 0.3f) + Vector3.up * 0.004f;
                cueStick.SetPositionAndRotation(tip, Quaternion.LookRotation(Quaternion.AngleAxis(4f, Vector3.Cross(Vector3.up, dir)) * dir));
            }
            UpdateGuide(cue, dir);
        }

        /// <summary>The guide: a line to where the white will hit, and which way the ball it hits will go.</summary>
        private void UpdateGuide(Vector3 cue, Vector3 dir)
        {
            if (aimLine == null) return;
            Vector3 end = cue + dir * 2.5f;
            bool hitBall = false;
            Vector3 hitBallCentre = default;
            if (Physics.SphereCast(cue, PoolRules.BallRadius * 0.98f, dir, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore))
            {
                end = cue + dir * hit.distance;
                for (int i = 1; i < balls.Length; i++)
                    if (balls[i] != null && hit.collider.transform == balls[i]) { hitBall = true; hitBallCentre = balls[i].position; break; }
            }
            aimLine.positionCount = 2;
            aimLine.SetPosition(0, cue);
            aimLine.SetPosition(1, end);
            if (targetLine == null) return;
            targetLine.enabled = hitBall;
            if (!hitBall) return;
            Vector3 push = hitBallCentre - end;
            push.y = 0f;
            targetLine.positionCount = 2;
            targetLine.SetPosition(0, hitBallCentre);
            targetLine.SetPosition(1, hitBallCentre + push.normalized * 0.4f);
        }

        private void ShowAimVisuals(bool on)
        {
            bool striking = Time.time - _strikeAt < 0.35f;
            if (cueStick != null) cueStick.gameObject.SetActive(on || striking || _npcCue);
            if (aimLine != null) aimLine.enabled = on;
            if (targetLine != null && !on) targetLine.enabled = false;
        }

        // ---------------------------------------------------------------- the strike (everyone sees the cue go)

        [Rpc(SendTo.Everyone)]
        private void ShotFxRpc(Vector2 direction, float power, byte side)
        {
            Audio.Sfx.At(Audio.Sfx.PoolStrike, balls[PoolRules.Cue].position, Mathf.Lerp(0.4f, 1f, power), 0.05f, 20f);
            _strikeAt = Time.time;
            _strikeDir = direction;
            _strikePower = power;
            _strikeStart = LocalOf(balls[PoolRules.Cue].position); // where the white was as it was struck
        }

        [Rpc(SendTo.Everyone)]
        private void PotFxRpc(byte ball)
        {
            if (ball < balls.Length && balls[ball] != null) Audio.Sfx.At(Audio.Sfx.PoolPocket, balls[ball].position, 0.85f, 0.05f, 20f);
            if (!Minigame.IsOwnedBy(this) || MinigameHud.Instance == null) return;
            string what = ball == PoolRules.Cue ? Loc.T("In-off! The white's gone down") : ball == PoolRules.Black ? Loc.T("The black's down!") : PoolRules.GroupOf(ball) == BallGroup.Reds ? Loc.T("Red down") : Loc.T("Yellow down");
            MinigameHud.Instance.Toast(what);
        }

        /// <summary>The cue thrusts through the white when anyone shoots (players don't have a cue in their hands yet).</summary>
        private void UpdateStrikeVisual()
        {
            float since = Time.time - _strikeAt;
            if (cueStick == null || since > 0.35f || since < 0f) return;
            if (_view == View.Aim) return;
            cueStick.gameObject.SetActive(true);
            Vector3 cue = WorldOf(_strikeStart);
            Vector3 dir = WorldDirection(_strikeDir);
            float back = since < 0.08f ? Mathf.Lerp(0.05f + _strikePower * 0.3f, -0.03f, since / 0.08f) : -0.03f;
            cueStick.SetPositionAndRotation(cue - dir * (PoolRules.BallRadius + back), Quaternion.LookRotation(dir));
        }

        private Vector2 _strikeStart;
        private bool _npcCue;

        /// <summary>
        /// A customer lining up a shot (everyone sees it): the table's real cue lies along the line of their shot, tip
        /// just behind the white, with slow practice strokes, so they look like they're actually cueing (the cue in
        /// their hand is put away while they aim). The strike itself is UpdateStrikeVisual.
        /// </summary>
        private void UpdateNpcCue()
        {
            bool wasShown = _npcCue;
            _npcCue = false;
            if (cueStick == null || balls == null || balls.Length <= PoolRules.Cue) return;
            bool playerAiming = Minigame.IsOwnedBy(this) && _view == View.Aim;
            if (playerAiming || Time.time - _strikeAt < 0.35f) return; // the player's own aim, or the strike, has the cue
            Vector3 white = BallWorld(PoolRules.Cue);
            Customer shooter = null;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || !c.IsLiningUpPoolShot) continue;
                Vector3 d = c.transform.position - white;
                d.y = 0f;
                if (d.magnitude < 2.6f) { shooter = c; break; }
            }
            if (shooter == null)
            {
                if (wasShown) cueStick.gameObject.SetActive(false);
                return;
            }
            Vector3 dir = shooter.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            dir.Normalize();
            float stroke = (Mathf.Sin(Time.time * 3.2f + shooter.NetworkObjectId % 7) * 0.5f + 0.5f) * 0.1f;
            Vector3 tip = white - dir * (PoolRules.BallRadius + 0.02f + stroke) + Vector3.up * 0.004f;
            cueStick.SetPositionAndRotation(tip, Quaternion.LookRotation(Quaternion.AngleAxis(4f, Vector3.Cross(Vector3.up, dir)) * dir));
            cueStick.gameObject.SetActive(true);
            _npcCue = true;
        }

        // ---------------------------------------------------------------- the other shots

        private Vector3 TvPosition(out Vector3 lookAt)
        {
            // The side of the table the camera's already on, high and wide like the telly.
            var cam = MinigameCamera.Instance.transform.position;
            Vector3 a = transform.TransformPoint(new Vector3(0f, 2.35f, -1.95f));
            Vector3 b = transform.TransformPoint(new Vector3(0f, 2.35f, 1.95f));
            Vector3 pos = (cam - a).sqrMagnitude < (cam - b).sqrMagnitude ? a : b;

            // Look at the action: the middle of the moving balls, pulled towards the table centre.
            Vector3 sum = Vector3.zero;
            int n = 0;
            for (int i = 0; i < balls.Length; i++)
                if (balls[i] != null && balls[i].gameObject.activeSelf) { sum += balls[i].position; n++; }
            Vector3 middle = n > 0 ? sum / n : Centre;
            lookAt = Vector3.Lerp(Centre, Vector3.Lerp(middle, BallWorld(PoolRules.Cue), 0.5f), 0.6f);
            // Slide along the rail a little to follow the white.
            Vector3 along = transform.right * Mathf.Clamp(LocalOf(BallWorld(PoolRules.Cue)).x * 0.5f, -0.6f, 0.6f);
            return pos + along;
        }

        private void ShotFollow()
        {
            Vector3 pos = TvPosition(out var look);
            MinigameCamera.Instance.Shot(pos, look, 44f, Time.time - _strikeAt < 0.6f ? 2.5f : 4f);
        }

        private void ShotWatch()
        {
            // A customer lining up: over their shoulder. Otherwise the TV angle on the white.
            var seat = SeatOf(IsPractice ? 0 : _turn.Value);
            if (seat.IsCustomer && NetworkManager.SpawnManager != null
                && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(seat.Id, out var obj) && obj != null)
            {
                var c = obj.GetComponent<Customer>();
                Vector3 cue = BallWorld(PoolRules.Cue);
                Vector3 toCue = cue - c.transform.position;
                toCue.y = 0f;
                if (toCue.magnitude < 2.2f && c.IsLiningUpPoolShot)
                {
                    Vector3 fwd = toCue.normalized;
                    Vector3 right = Vector3.Cross(Vector3.up, fwd);
                    Vector3 pos = c.transform.position - fwd * 0.75f + right * 0.45f + Vector3.up * 1.45f;
                    MinigameCamera.Instance.Shot(pos, cue + fwd * 0.6f, 50f, 3f);
                    return;
                }
            }
            Vector3 tv = TvPosition(out var look);
            MinigameCamera.Instance.Shot(tv, Vector3.Lerp(look, BallWorld(PoolRules.Cue), 0.4f), 46f, 2.5f);
        }

        private void ShotOrbit()
        {
            _orbit += 16f * Time.deltaTime;
            Vector3 offset = Quaternion.Euler(0f, _orbit, 0f) * Vector3.forward * 2.6f;
            MinigameCamera.Instance.Shot(Centre + offset + Vector3.up * 1.25f, Centre, 45f, 2f);
        }

        // ---------------------------------------------------------------- HUD

        private void UpdateHud()
        {
            var hud = MinigameHud.Instance;
            if (hud == null) return;
            string Side(int s)
            {
                var g = GroupOf(s);
                string colour = g == BallGroup.Reds ? Loc.T("<color=#ff6655>REDS</color>") : g == BallGroup.Yellows ? Loc.T("<color=#ffd84a>YELLOWS</color>") : Loc.T("open");
                string left = g == BallGroup.Open ? "" : Remaining(g) == 0 ? Loc.T(" · on the black") : Loc.F(" · {0} left", Remaining(g));
                return $"<b>{SideName(s)}</b> <size=22>({colour}{left})</size>";
            }
            string header = _state.Value == PoolState.Over
                ? $"<size=46><b>{(_winner.Value > 0 ? SideName(_winner.Value - 1) + (_winner.Value - 1 == LocalSide ? " WIN!" : " WINS!") : "GAME OVER")}</b></size>"
                : IsPractice ? $"{Side(0)}  <size=22>practice</size>"
                : Loc.F("{0}   v   {1}{2}", Side(0), Side(1), (_stake.Value > 0 ? Loc.F("   <size=22>({0} on it)</size>", Bar.Money.Format(_stake.Value)) : ""));
            string turn = _state.Value != PoolState.Playing ? ""
                : _moving.Value ? "..."
                : IsMyTurn ? Loc.T("<color=#8fe388><b>YOUR SHOT</b></color>")
                : Loc.F("{0}'s shot", SideName(_turn.Value));
            string hint = _view switch
            {
                View.Aim => _drawing ? Loc.T("Pull back for power · release to strike · push forward to ease off")
                    : Loc.T("Mouse: aim (Shift: fine) · mouse up/down: camera · scroll: zoom · hold LMB + pull back: shoot · Tab: step away · Q Q: concede"),
                View.Over => Loc.T("Tab: back to the pub"),
                _ => Loc.T("Tab: step away") + (LocalSide >= 0 ? Loc.T(" · Q Q: concede") : ""),
            };
            hud.Set(header + (turn.Length > 0 ? $"\n<size=26>{turn}</size>" : ""), Message, hint, _view == View.Aim && _drawing ? _draw : -1f);
        }
    }
}
