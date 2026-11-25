using BarOwner.Customers;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>
    /// What staff do when there's nothing to do. After a while stood idle they have a natter with a colleague who's
    /// also free, chat to a customer at the bar (a charming one cheers them up a bit), or nip outside for a smoke
    /// (one at a time, only when the bar's quiet). The moment there's work (someone waiting to be served, the rack
    /// running dry, a table order) they drop it and get back to it; a smoker only comes back early if a queue builds.
    /// Bouncers stay on the door.
    /// </summary>
    public partial class StaffWorker
    {
        private enum Downtime : byte { None, Colleague, Customer, Smoke }

        [Header("Downtime")]
        [SerializeField, Tooltip("Seconds stood idle before they find something to pass the time.")] private Vector2 idleBeforeDowntime = new(8f, 18f);
        [SerializeField] private Vector2 chatSeconds = new(14f, 28f);
        [SerializeField] private Vector2 smokeSeconds = new(35f, 70f);
        [SerializeField, Tooltip("Customers queuing before a smoker cuts their break short.")] private int smokerComesBackAt = 3;

        private Downtime _downtime;
        private float _idleSince = -1f, _idleNeeded, _downtimeUntil, _nextLineAt, _nextWorkCheck;
        private StaffWorker _chatMate;
        private Customer _chatCustomer;
        private bool _chatSpeaksFirst;
        private Vector3 _downtimeSpot;

        private static StaffWorker _smoker;

        /// <summary>Free for a natter: on shift, stood idle, not a bouncer, not already busy passing the time.</summary>
        private bool FreeToChat => IsSpawned && _task == Task.None && _role.Value != StaffRole.Bouncer && _downtime == Downtime.None && _manager != null;

        /// <summary>SERVER, from the idle (Task.None) branch after each Think: count up the idle time and maybe start something.</summary>
        private void ServerIdleTick()
        {
            if (_task != Task.None || _role.Value == StaffRole.Bouncer || ChefOnTheGo()) { _idleSince = -1f; return; }
            if (_idleSince < 0f)
            {
                _idleSince = Time.time;
                _idleNeeded = Random.Range(idleBeforeDowntime.x, idleBeforeDowntime.y);
                return;
            }
            if (Time.time - _idleSince < _idleNeeded) return;
            _idleSince = -1f;
            StartDowntime();
        }

        private void StartDowntime()
        {
            float roll = Random.value;
            // A smoke: only one out at a time, only when nobody's waiting, and not every time.
            if (roll < 0.25f && _smoker == null && WaitingAtBar() == 0 && StartSmoke()) return;
            if (roll < 0.65f && StartColleagueChat()) return;
            if (StartCustomerChat()) return;
            StartColleagueChat();
        }

        // ---------------------------------------------------------------- the three ways to pass the time

        private bool StartColleagueChat()
        {
            StaffWorker best = null;
            float bestDistance = 12f;
            foreach (var w in All)
            {
                if (w == null || w == this || !w.FreeToChat) continue;
                float d = HorizontalDistance(w.transform.position);
                if (d < bestDistance) { best = w; bestDistance = d; }
            }
            if (best == null) return false;
            float length = Random.Range(chatSeconds.x, chatSeconds.y);
            // We go to them: stand 0.9 m off, facing each other.
            Vector3 toUs = transform.position - best.transform.position;
            toUs.y = 0f;
            if (toUs.sqrMagnitude < 0.01f) toUs = best.transform.right;
            BeginDowntime(Downtime.Colleague, length, best.transform.position + toUs.normalized * 0.9f);
            _chatMate = best;
            _chatSpeaksFirst = true;
            best.BeginDowntime(Downtime.Colleague, length, best.transform.position);
            best._chatMate = this;
            best._chatSpeaksFirst = false;
            best._nextLineAt = Time.time + 1.6f;
            return true;
        }

        private bool StartCustomerChat()
        {
            Customer best = null;
            float bestDistance = 3.8f; // across the bar
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || c.State != CustomerState.Drinking || c.IsTroublemaker) continue;
                float d = HorizontalDistance(c.transform.position);
                if (d < bestDistance) { best = c; bestDistance = d; }
            }
            if (best == null) return false;
            BeginDowntime(Downtime.Customer, Random.Range(chatSeconds.x * 0.7f, chatSeconds.y * 0.7f), transform.position);
            _chatCustomer = best;
            _chatSpeaksFirst = true;
            return true;
        }

        private bool StartSmoke()
        {
            var director = CustomerDirector.Instance;
            if (director == null) return false;
            // Out the front, round to the side of the door, clear of the way in.
            Vector3 exit = director.ExitPosition;
            Vector3 side = Vector3.Cross(Vector3.up, (exit - _manager.SecurityPosition).normalized);
            if (side.sqrMagnitude < 0.01f) side = Vector3.right;
            Vector3 spot = exit + side.normalized * (1.8f + 0.5f * _slot);
            if (UnityEngine.AI.NavMesh.SamplePosition(spot, out var hit, 2f, UnityEngine.AI.NavMesh.AllAreas)) spot = hit.position;
            else spot = exit;
            _smoker = this;
            BeginDowntime(Downtime.Smoke, Random.Range(smokeSeconds.x, smokeSeconds.y), spot);
            SetStatus(Pick(SmokeOut));
            return true;
        }

        private void BeginDowntime(Downtime kind, float seconds, Vector3 spot)
        {
            _downtime = kind;
            _task = Task.Downtime;
            _downtimeUntil = Time.time + seconds;
            _downtimeSpot = spot;
            _nextLineAt = Time.time + 1f;
            _nextWorkCheck = Time.time + 1f;
            MoveTo(spot);
        }

        // ---------------------------------------------------------------- each frame (server, Task.Downtime)

        private void UpdateDowntime()
        {
            // Work comes first.
            if (Time.time >= _nextWorkCheck)
            {
                _nextWorkCheck = Time.time + 1f;
                if (_downtime == Downtime.Smoke ? WaitingAtBar() >= smokerComesBackAt : WorkWaiting())
                {
                    if (_downtime == Downtime.Smoke) SetStatus(Loc.T("Right, back to it!"));
                    EndDowntime(goIdle: false);
                    return;
                }
            }
            if (Time.time >= _downtimeUntil) { EndDowntime(goIdle: true); return; }

            switch (_downtime)
            {
                case Downtime.Colleague:
                    if (_chatMate == null || !_chatMate.IsSpawned || _chatMate._chatMate != this) { EndDowntime(goIdle: true); return; }
                    if (Arrived(0.3f)) FaceTowards(_chatMate.transform.position - transform.position);
                    if (Time.time >= _nextLineAt)
                    {
                        _nextLineAt = Time.time + Random.Range(3.5f, 5f);
                        SetStatus(Pick(StaffBanter));
                    }
                    break;

                case Downtime.Customer:
                    if (_chatCustomer == null || !_chatCustomer.IsSpawned || _chatCustomer.State != CustomerState.Drinking) { EndDowntime(goIdle: true); return; }
                    FaceTowards(_chatCustomer.transform.position - transform.position);
                    if (Time.time >= _nextLineAt)
                    {
                        _nextLineAt = Time.time + Random.Range(4f, 6f);
                        if (_chatSpeaksFirst) SetStatus(Pick(ToCustomer));
                        else
                        {
                            _chatCustomer.ServerGameLine(Pick(FromCustomer));
                            // A bit of charm goes a long way.
                            _chatCustomer.ServerAdjustMood(0.01f * Mathf.Max(0, _data.Charm - 1), null);
                        }
                        _chatSpeaksFirst = !_chatSpeaksFirst;
                    }
                    break;

                case Downtime.Smoke:
                    if (Arrived(0.4f))
                    {
                        // Facing the street, having a fag.
                        var director = CustomerDirector.Instance;
                        if (director != null) FaceTowards(director.ExitPosition - _manager.SecurityPosition);
                        if (Time.time >= _nextLineAt)
                        {
                            _nextLineAt = Time.time + Random.Range(12f, 20f);
                            SetStatus(Pick(Smoking));
                        }
                    }
                    break;
            }
        }

        private void EndDowntime(bool goIdle)
        {
            var mate = _chatMate;
            ClearDowntime();
            if (mate != null && mate._chatMate == this) { mate.ClearDowntime(); mate._task = Task.None; }
            _task = Task.None;
            _nextThinkAt = Time.time;
            if (goIdle) GoIdle();
        }

        private void ClearDowntime()
        {
            if (_smoker == this) _smoker = null;
            if (_downtime != Downtime.None && _downtime != Downtime.Smoke) SetStatus("");
            _downtime = Downtime.None;
            _chatMate = null;
            _chatCustomer = null;
        }

        /// <summary>A chef with food on (or orders waiting) never wanders off: it'd burn.</summary>
        private bool ChefOnTheGo()
        {
            if (_role.Value != StaffRole.Chef) return false;
            foreach (var s in Kitchen.CookingStation.All)
                if (s != null && s.IsSpawned && s.Dish != Kitchen.DishType.None && (s.Cook == this || s.Cook == null)) return true;
            return Kitchen.Kitchen.NextDishToCook() != Kitchen.DishType.None;
        }

        /// <summary>Anything this member of staff should be doing instead of chatting?</summary>
        private bool WorkWaiting()
        {
            if (ChefOnTheGo()) return true;
            var sink = Bar.GlassSink.Instance;
            if (sink != null && sink.Clean <= 2 && sink.Dirty > 0) return true;
            foreach (var c in Customer.All)
            {
                if (c == null || !c.IsSpawned || _manager.IsCustomerClaimed(c)) continue;
                if (IsWaiter ? IsTableOrder(c) : IsWaiting(c)) return true;
            }
            return false;
        }

        private static int WaitingAtBar()
        {
            int n = 0;
            foreach (var c in Customer.All) if (IsWaiting(c)) n++;
            return n;
        }

        /// <summary>What their hands are doing while passing the time (talking, smoking).</summary>
        private WorkAnim DowntimeAnim => _downtime switch
        {
            Downtime.Colleague or Downtime.Customer when Arrived(0.3f) => WorkAnim.Talk,
            Downtime.Smoke when Arrived(0.4f) => WorkAnim.Smoke,
            _ => WorkAnim.None,
        };

        private static string Pick(string[] lines) => lines[Random.Range(0, lines.Length)];

        private static readonly string[] StaffBanter =
        {
            Loc.T("Did you see the state of table four?"), Loc.T("Is it me or is the lager tasting off?"), Loc.T("Who's on tomorrow?"),
            Loc.T("My feet are killing me."), Loc.T("That bloke's been nursing one pint for an hour."), Loc.T("Boss is in a good mood today."),
            Loc.T("Fancy a drink after we close?"), Loc.T("I'm swapping my Saturday, don't tell anyone."), Loc.T("Quiet one, isn't it?"),
            Loc.T("Someone's been sick in the gents again."), Loc.T("Have you had your break yet?"), Loc.T("I'm skint till payday."),
            Loc.T("He tipped me a quid! A whole quid!"), Loc.T("Did you change the bitter?"), Loc.T("Honestly, students..."),
        };

        private static readonly string[] ToCustomer =
        {
            Loc.T("Busy day?"), Loc.T("Get you anything else, love?"), Loc.T("How's the pint?"), Loc.T("Not seen you in here before."),
            Loc.T("Watching the match later?"), Loc.T("Off anywhere nice this weekend?"), Loc.T("You look like you needed that."),
        };

        private static readonly string[] FromCustomer =
        {
            Loc.T("Not bad, can't complain."), Loc.T("Lovely, cheers."), Loc.T("Don't get me started on work..."), Loc.T("Best pint round here."),
            Loc.T("Might stay for one more."), Loc.T("Ha! Go on then."), Loc.T("Same as ever."),
        };

        private static readonly string[] SmokeOut = { Loc.T("Just nipping out for five."), Loc.T("Popping out for a fag."), Loc.T("Two minutes, I'm gasping.") };
        private static readonly string[] Smoking = { "*puff*", Loc.T("Freezing out here."), Loc.T("Ahh, that's better."), Loc.T("Nearly done...") };
    }
}
