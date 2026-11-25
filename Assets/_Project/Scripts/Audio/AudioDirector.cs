using BarOwner.Economy;
using UnityEngine;

namespace BarOwner.Audio
{
    /// <summary>
    /// The pub's sound (one in the scene, made by the scene builder): sets up <see cref="Sfx"/>, and runs the
    /// ambience: a room tone, the street outside, and the crowd's murmur, which swells with how many are in
    /// (an empty pub is quiet; a packed Friday is a wall of chatter). Money landing in the till chinks.
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        [SerializeField] private SfxLibrary library;
        [SerializeField, Tooltip("Middle of the bar room (the crowd and room tone come from here).")] private Transform barRoom;
        [SerializeField, Tooltip("Out on the street.")] private Transform street;
        [SerializeField, Tooltip("Customers in for the murmur to be at full volume.")] private int fullCrowd = 30;

        private AudioSource _murmur, _tone, _street;
        private float _murmurVolume;
        private float _nextChatterAt;

        private void Awake()
        {
            Sfx.Init(library, this);
            var room = barRoom != null ? barRoom : transform;
            _tone = Sfx.Loop(Sfx.RoomTone, room, 0.35f, 30f);
            if (_tone != null) { _tone.minDistance = 8f; _tone.Play(); }
            _murmur = Sfx.Loop(Sfx.CrowdMurmur, room, 0f, 34f);
            if (_murmur != null) { _murmur.minDistance = 7f; _murmur.spread = 160f; _murmur.Play(); }
            _street = Sfx.Loop(Sfx.Street, street != null ? street : room, 0.5f, 26f);
            if (_street != null) { _street.minDistance = 5f; _street.Play(); }
        }

        private void OnEnable() => BarTill.MoneyReceived += OnMoney;
        private void OnDisable() => BarTill.MoneyReceived -= OnMoney;

        /// <summary>
        /// People near you chatting: every second or so, someone sat or stood with their mates says something in
        /// their own voice. Far-off conversation is the murmur loop; this is the table next to you.
        /// </summary>
        private void UpdateChatter()
        {
            if (Time.unscaledTime < _nextChatterAt) return;
            _nextChatterAt = Time.unscaledTime + Random.Range(0.5f, 1.3f);
            var all = Customers.Customer.All;
            if (all.Count == 0) return;
            Vector3 ear = Sfx.ListenerPosition;
            for (int tries = 0; tries < 5; tries++)
            {
                var c = all[Random.Range(0, all.Count)];
                if (c == null || c.GroupId == 0) continue;
                if (c.State != Customers.CustomerState.Drinking && c.State != Customers.CustomerState.WaitingAtTable) continue;
                if ((c.transform.position - ear).sqrMagnitude > 11f * 11f) continue;
                string name = c.DisplayName;
                Sfx.Voice(c.transform, Characters.NpcNames.IsFemale(name), Sfx.PitchFor(name), c.IsSloshed ? 0.5f : 0.38f, 11f);
                return;
            }
        }

        private void OnMoney(int pence, Vector3 where)
        {
            if (pence > 0) Sfx.At(Sfx.Coins, where, Mathf.Lerp(0.35f, 0.7f, pence / 2000f), 0.08f, 16f, 0.15f);
        }

        private void Update()
        {
            UpdateChatter();
            if (_murmur == null) return;
            // A few people murmur quietly; a full house is loud. Eased so it doesn't jump as people come and go.
            float crowd = Mathf.Clamp01(Customers.Customer.All.Count / (float)Mathf.Max(1, fullCrowd));
            float target = crowd <= 0f ? 0f : Mathf.Lerp(0.12f, 0.85f, Mathf.Sqrt(crowd));
            _murmurVolume = Mathf.MoveTowards(_murmurVolume, target, Time.deltaTime * 0.15f);
            float ambience = UI.GameSettings.AmbienceVolume;
            _murmur.volume = _murmurVolume * ambience;
            if (_tone != null) _tone.volume = 0.35f * ambience;
            if (_street != null) _street.volume = 0.5f * ambience;
            _murmur.pitch = Mathf.Lerp(0.97f, 1.04f, crowd); // a busier room gets a touch higher and livelier
        }
    }
}
