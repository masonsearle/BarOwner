using BarOwner.Customers;
using BarOwner.UI;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using BarOwner.Localization;

namespace BarOwner.Games
{
    /// <summary>
    /// The darts minigame on this machine. Shots:
    /// - Aim: from the oche at eye height, zoomed on the board; a swaying aim marker (hold RMB to steady your
    ///   breath for a moment, then it gets worse); LMB throws.
    /// - Follow: each dart flies in and the camera pushes in on where it landed (a long hold and a slow arc for a
    ///   180 or the checkout).
    /// - Watch: a side angle on the oche and board, or over a customer's shoulder as they line up.
    /// - Over: a slow arc in front of the board with the result.
    /// Tab steps away, Q twice concedes.
    /// </summary>
    public partial class DartBoard
    {
        private enum View { None, Aim, Follow, Watch, Over }

        [Header("Minigame")]
        [SerializeField, Tooltip("The aim marker (on the board face, only shown to the thrower).")] private Transform reticle;
        [SerializeField, Tooltip("A dart that flies to the board when anyone throws.")] private Transform flyingDart;
        [SerializeField] private float aimSensitivity = 0.00022f;
        [SerializeField, Tooltip("How far (m) your aim wanders on its own.")] private float sway = 0.014f;
        [SerializeField] private float flightSeconds = 0.22f;

        private View _view;
        private Vector2 _aim;
        private float _steady = 1f;
        private float _flightEnd, _flightStart;
        private Vector3 _flightFrom, _flightTo;
        private float _fxAt = -10f;
        private Vector2 _fxPos;
        private byte _fxKind;
        private float _concedeArmedUntil;
        private float _orbit;
        private bool _wasMyTurn;
        private float _swaySeed;

        private void EnterMinigame()
        {
            if (!Minigame.Enter(this)) return;
            _view = View.Watch;
            _aim = SegmentPoint(20, (TrebleIn + TrebleOut) * 0.5f);
            _steady = 1f;
            _swaySeed = Random.value * 100f;
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(true);
        }

        private void LeaveMinigame()
        {
            Minigame.Exit(this);
            _view = View.None;
            if (reticle != null) reticle.gameObject.SetActive(false);
            if (MinigameHud.Instance != null) MinigameHud.Instance.Show(false);
        }

        private void MinigameUpdate()
        {
            UpdateFlight();
            bool myTurn = IsSpawned && IsMyTurn;
            if (myTurn && !_wasMyTurn && !Minigame.IsOwnedBy(this) && !IsPractice) PubAlerts.Raise(Loc.T("Your throw at the darts!"), AlertKind.Info);
            _wasMyTurn = myTurn;
            if (!Minigame.IsOwnedBy(this)) return;
            if (_state.Value == DartsState.Idle || _state.Value == DartsState.Waiting) { LeaveMinigame(); return; }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            bool input = !GameMenus.AnyOpen && kb != null && mouse != null;
            if (input && kb.tabKey.wasPressedThisFrame) { LeaveMinigame(); return; }
            if (input && kb.qKey.wasPressedThisFrame && LocalSide >= 0 && _state.Value == DartsState.Playing)
            {
                if (Time.unscaledTime < _concedeArmedUntil) ConcedeRpc();
                else { _concedeArmedUntil = Time.unscaledTime + 2f; PlayerHUD.ShowLocalMessage(IsPractice ? Loc.T("Press Q again to stop") : Loc.T("Press Q again to concede"), 2f); }
            }

            float sinceFx = Time.time - _fxAt;
            float holdFx = _fxKind >= 2 && _fxKind <= 3 ? 2.4f : 0.95f;
            View want = _state.Value == DartsState.Over && sinceFx > holdFx ? View.Over
                : sinceFx < holdFx ? View.Follow
                : myTurn ? View.Aim : View.Watch;
            if (want != _view)
            {
                if (want == View.Over || (want == View.Follow && _fxKind >= 2)) _orbit = 0f;
                _view = want;
            }

            switch (_view)
            {
                case View.Aim: UpdateAim(input ? mouse : null); break;
                case View.Follow: ShotFollow(); break;
                case View.Watch: ShotWatch(); break;
                case View.Over: ShotOrbit(); break;
            }
            if (reticle != null && _view != View.Aim && reticle.gameObject.activeSelf) reticle.gameObject.SetActive(false);
            UpdateHud();
        }

        // ---------------------------------------------------------------- aiming

        private Vector2 SwayNow(float scale)
        {
            float t = Time.time * 0.9f;
            float x = Mathf.PerlinNoise(t, _swaySeed) - 0.5f;
            float y = Mathf.PerlinNoise(_swaySeed + 3.1f, t) - 0.5f;
            float tremor = Mathf.Sin(Time.time * 11f) * 0.08f;
            return new Vector2(x + tremor, y - tremor) * 2f * sway * scale;
        }

        private void UpdateAim(Mouse mouse)
        {
            float swayScale = 1f;
            if (mouse != null)
            {
                Vector2 delta = mouse.delta.ReadValue();
                _aim += delta * aimSensitivity;
                if (_aim.magnitude > 0.3f) _aim = _aim.normalized * 0.3f;

                // Hold your breath: steady for a moment, then the shakes.
                bool holding = mouse.rightButton.isPressed;
                if (holding && _steady > 0f) { _steady = Mathf.Max(0f, _steady - 0.45f * Time.deltaTime); swayScale = 0.3f; }
                else if (holding) swayScale = 1.8f;
                else _steady = Mathf.Min(1f, _steady + 0.3f * Time.deltaTime);

                if (mouse.leftButton.wasPressedThisFrame)
                {
                    Vector2 landing = _aim + SwayNow(swayScale) + Random.insideUnitCircle * 0.004f;
                    ThrowRpc(landing);
                }
            }

            Vector2 marker = _aim + SwayNow(swayScale);
            if (reticle != null)
            {
                if (!reticle.gameObject.activeSelf) reticle.gameObject.SetActive(true);
                reticle.SetPositionAndRotation(BoardToWorld(marker, 0.036f), Quaternion.LookRotation(-FaceForward));
            }
            Vector3 eye = OchePosition + Vector3.up * 1.6f + ViewerRight * 0.1f;
            MinigameCamera.Instance.Shot(eye, Vector3.Lerp(FacePosition, BoardToWorld(marker), 0.5f), 17f, 10f);
        }

        // ---------------------------------------------------------------- darts landing (everyone)

        [Rpc(SendTo.Everyone)]
        private void DartFxRpc(Vector2 position, int score, FixedString32Bytes label, byte fx, byte side)
        {
            // Fly a dart in from the thrower's hand.
            _flightFrom = OchePosition + Vector3.up * 1.55f + ViewerRight * 0.15f - FaceForward * 0.4f;
            _flightTo = BoardToWorld(position);
            _flightStart = Time.time;
            _flightEnd = Time.time + flightSeconds;
            Audio.Sfx.AtDelayed(Audio.Sfx.DartThunk, _flightTo, flightSeconds, 0.9f);
            if (flyingDart != null) flyingDart.gameObject.SetActive(true);
            RefreshDarts();

            _fxAt = Time.time + flightSeconds; // the camera beat starts as it lands
            _fxPos = position;
            _fxKind = fx;
            if (Minigame.IsOwnedBy(this) && MinigameHud.Instance != null)
                MinigameHud.Instance.Toast(fx == 1 ? Loc.T("BUST!") : fx == 2 ? Loc.T("GAME SHOT!") : fx == 3 ? Loc.T("ONE HUNDRED AND EIGHTY!") : label.ToString());
        }

        private void UpdateFlight()
        {
            if (flyingDart == null || !flyingDart.gameObject.activeSelf) return;
            float t = Mathf.InverseLerp(_flightStart, _flightEnd, Time.time);
            Vector3 p = Vector3.Lerp(_flightFrom, _flightTo, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 0.08f;
            flyingDart.SetPositionAndRotation(p, Quaternion.LookRotation(FaceForward)); // tip first (the body trails behind, towards the thrower)
            if (t >= 1f)
            {
                flyingDart.gameObject.SetActive(false);
                RefreshDarts();
            }
        }

        // ---------------------------------------------------------------- the other shots

        private void ShotFollow()
        {
            // Push in on where it landed; a big moment gets a slow arc round the board.
            Vector3 hit = BoardToWorld(_fxPos);
            if (_fxKind >= 2)
            {
                _orbit += 14f * Time.deltaTime;
                Vector3 dir = Quaternion.AngleAxis(_orbit - 20f, Vector3.up) * FaceForward;
                MinigameCamera.Instance.Shot(FacePosition + dir * 0.9f + Vector3.up * 0.05f, FacePosition, 34f, 3f);
                return;
            }
            Vector3 pos = BoardToWorld(_fxPos, 0.55f) + ViewerRight * 0.12f + Vector3.up * 0.04f;
            MinigameCamera.Instance.Shot(pos, hit, 34f, Time.time < _fxAt ? 3f : 6f);
        }

        private void ShotWatch()
        {
            // A customer lining up: over their shoulder.
            var seat = SeatOf(Turn);
            if (seat.IsCustomer && NetworkManager.SpawnManager != null
                && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(seat.Id, out var obj) && obj != null)
            {
                var c = obj.GetComponent<Customer>();
                if (c != null && c.IsLiningUpDart)
                {
                    Vector3 fwd = FacePosition - c.transform.position;
                    fwd.y = 0f;
                    fwd.Normalize();
                    Vector3 right = Vector3.Cross(Vector3.up, fwd);
                    MinigameCamera.Instance.Shot(c.transform.position - fwd * 0.6f + right * 0.35f + Vector3.up * 1.65f, FacePosition, 26f, 3f);
                    return;
                }
            }
            // Side on: the oche and the board in one frame.
            Vector3 mid = Vector3.Lerp(OchePosition, FacePosition, 0.45f);
            var cam = MinigameCamera.Instance.transform.position;
            Vector3 a = mid + ViewerRight * 1.6f, b = mid - ViewerRight * 1.6f;
            Vector3 pos = ((cam - a).sqrMagnitude < (cam - b).sqrMagnitude ? a : b);
            pos.y = OchePosition.y + 1.55f;
            MinigameCamera.Instance.Shot(pos, Vector3.Lerp(FacePosition, OchePosition + Vector3.up * 1.4f, 0.4f), 50f, 3f);
        }

        private void ShotOrbit()
        {
            _orbit += 10f * Time.deltaTime;
            Vector3 dir = Quaternion.AngleAxis(Mathf.Sin(_orbit * Mathf.Deg2Rad * 3f) * 30f, Vector3.up) * FaceForward;
            MinigameCamera.Instance.Shot(FacePosition + dir * 1.7f + Vector3.up * 0.1f, FacePosition, 40f, 2f);
        }

        // ---------------------------------------------------------------- HUD

        private void UpdateHud()
        {
            var hud = MinigameHud.Instance;
            if (hud == null) return;
            string Side(int s)
            {
                int left = Left(s);
                string finish = left == 50 ? Loc.T(" · bull to finish") : left <= 40 && left % 2 == 0 && left > 0 ? Loc.F(" · D{0} to finish", left / 2) : "";
                return $"<b>{SideName(s)}</b> <size=40>{left}</size><size=22>{finish}</size>";
            }
            string header = _state.Value == DartsState.Over
                ? $"<size=46><b>{(_winner.Value > 0 ? SideName(_winner.Value - 1) + (_winner.Value - 1 == LocalSide ? " WIN!" : " WINS!") : "GAME OVER")}</b></size>"
                : IsPractice || _b.Value.IsEmpty ? $"{Side(0)}  <size=22>practice</size>"
                : Loc.F("{0}     v     {1}{2}", Side(0), Side(1), (_stake.Value > 0 ? Loc.F("   <size=22>({0} on it)</size>", Bar.Money.Format(_stake.Value)) : ""));
            int visit = 0;
            int darts = DartsThisVisit;
            if (darts > 0) for (int i = 0; i < _hits.Count; i++) visit += _hits[i].Score;
            string turn = _state.Value != DartsState.Playing ? ""
                : BetweenVisits ? "..."
                : IsMyTurn ? Loc.F("<color=#8fe388><b>YOUR THROW</b></color>  <size=22>dart {0} of 3{1}</size>", darts + 1, (darts > 0 ? Loc.F(" · {0} this visit", visit) : ""))
                : Loc.F("{0} to throw", SideName(Turn));
            string hint = _view == View.Aim
                ? Loc.T("Mouse: aim · hold RMB: steady your breath (not for long) · LMB: throw · Tab: step away · Q Q: concede")
                : _view == View.Over ? Loc.T("Tab: back to the pub") : Loc.T("Tab: step away") + (LocalSide >= 0 ? Loc.T(" · Q Q: concede") : "");
            hud.Set(header + (turn.Length > 0 ? $"\n<size=26>{turn}</size>" : ""), Message, hint, _view == View.Aim ? _steady : -1f, Loc.T("STEADY"));
        }
    }
}
