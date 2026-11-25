using BarOwner.Events;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Customers
{
    /// <summary>
    /// Theme nights (M7 phase 2): customers gather in front of tonight's stage to watch (and dance to the music),
    /// get up and sing at karaoke, and scribble quiz answers at their table. Poses are synced like the pool/darts
    /// ones, so every machine plays Dance / Sing / Quiz_Write once the art has them.
    /// </summary>
    public partial class Customer
    {
        public const byte PoseDance = 8, PoseSing = 9, PoseQuizWrite = 10;

        private float _showUntil, _nextShowMood;
        private Vector3 _performSpot, _performFacing;
        private float _performUntil;

        /// <summary>Up at the mic (karaoke): the crowd doesn't react as one of them.</summary>
        public bool IsPerforming => _activity == Activity.Perform;
        public bool IsWatchingShow => _activity == Activity.Show;
        public bool IsSeatedAtTable => _seatKind.Value != 0;

        // ---------------------------------------------------------------- watching (server)

        private bool TryStartShow()
        {
            var show = TonightShow.Current;
            var schedule = EventSchedule.Instance;
            if (show == null || schedule == null || !show.ServerCrowdWanted) return false;
            if (Random.value >= show.Keenness(_type.Value)) return false;
            if (Vector3.Distance(schedule.StagePosition, transform.position) > 25f) return false;
            _activity = Activity.Show;
            _showUntil = Time.time + Random.Range(40f, 90f);
            _nextShowMood = Time.time + 12f;
            MoveTo(schedule.CrowdSpot(_seed.Value + 911, out _poolFacing));
            return true;
        }

        private void UpdateShow()
        {
            var show = TonightShow.Current;
            var schedule = EventSchedule.Instance;
            if (show == null || schedule == null || !show.ServerCrowdWanted || Time.time > _showUntil) { EndActivity(goBackToSeat: true); return; }
            if (!Arrived()) return;
            FaceTowards(schedule.StagePosition - transform.position);
            byte want = show.CrowdDances && (_seed.Value % 3 != 0 || _drunk.Value > 0.4f) ? PoseDance : PoseNone;
            if (_pose.Value != want && (_pose.Value == PoseNone || _pose.Value == PoseDance)) _pose.Value = want;
            if (Time.time >= _nextShowMood)
            {
                _nextShowMood = Time.time + 15f;
                ServerAdjustMood(0.02f, Loc.F("enjoying the {0}", ThemeNights.Name(schedule.Tonight).ToLowerInvariant()));
            }
        }

        // ---------------------------------------------------------------- performing (karaoke)

        /// <summary>SERVER: free to get up and sing?</summary>
        public bool CanPerform => _state.Value == CustomerState.Drinking && _activity == Activity.None && _mingleTarget == null && !FoodKeepsThemHere && !IsTroublemaker;

        /// <summary>SERVER: up to the mic for a song.</summary>
        public void ServerStartPerform(Vector3 spot, Vector3 facing, float seconds)
        {
            _activity = Activity.Perform;
            _performSpot = spot;
            _performFacing = facing;
            _performUntil = Time.time + seconds + 12f; // plus walking there
            _pose.Value = PoseNone;
            MoveTo(spot);
        }

        /// <summary>SERVER: at the mic and ready to go?</summary>
        public bool AtMic => _activity == Activity.Perform && Arrived() && (transform.position - _performSpot).sqrMagnitude < 0.8f;

        public void ServerSing(bool singing)
        {
            if (_activity != Activity.Perform) return;
            _pose.Value = singing ? PoseSing : PoseNone;
        }

        public void ServerStopPerform()
        {
            if (_activity == Activity.Perform) EndActivity(goBackToSeat: true);
        }

        private void UpdatePerform()
        {
            _drinkUntil = Mathf.Max(_drinkUntil, Time.time + 1f);
            if (Time.time > _performUntil) { EndActivity(goBackToSeat: true); return; }
            if (Arrived()) FaceTowards(_performFacing);
        }

        // ---------------------------------------------------------------- the quiz

        /// <summary>SERVER: heads down writing answers (only shows at a table).</summary>
        public void ServerQuizWriting(bool writing)
        {
            if (writing && _activity == Activity.None && IsSeatedAtTable && _pose.Value == PoseNone) _pose.Value = PoseQuizWrite;
            else if (!writing && _pose.Value == PoseQuizWrite) _pose.Value = PoseNone;
        }

        private void EndShows()
        {
            if (_pose.Value == PoseDance || _pose.Value == PoseSing) _pose.Value = PoseNone;
        }
    }
}
