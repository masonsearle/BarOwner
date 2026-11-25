using System.Collections.Generic;
using BarOwner.Customers;
using BarOwner.Player;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Events
{
    /// <summary>
    /// Live music: a band (paid for when the pub opens) sets up round the amp and plays two sets, with a break in
    /// between. While they play, customers gather in front and dance; the better the room (and the drunker the
    /// crowd) the better it goes down. E at the amp asks the band for one more song (once a set).
    /// </summary>
    public class LiveMusicNight : TonightShow
    {
        private enum Phase : byte { Waiting, SettingUp, Set1, Break, Set2, Done }

        [SerializeField] private GameObject performerPrefab;
        [SerializeField] private float setUpHour = 19.5f;
        [SerializeField] private float set1Hour = 20f, break1Hour = 21f, set2Hour = 21.5f, endHour = 22.5f;

        private static readonly string[] BandNames =
        {
            Loc.T("The Flat Caps"), Loc.T("Damp Squib"), Loc.T("The Last Orders"), Loc.T("Pork Scratchings"), Loc.T("The Midlife Crisis"),
            Loc.T("Brass Monkeys"), Loc.T("The Dregs"), Loc.T("Northern Soulless"), Loc.T("Ring Road Revival"), Loc.T("The Sticky Carpets"),
        };
        private static readonly string[] SongNames =
        {
            Loc.T("a cover of a song you half know"), Loc.T("their new single"), Loc.T("a slow one"), Loc.T("the one everyone sings along to"),
            Loc.T("a ten-minute guitar solo"), Loc.T("a punk version of a pop song"), Loc.T("an old classic"),
        };

        private readonly NetworkVariable<Phase> _phase = new();
        private readonly NetworkVariable<FixedString64Bytes> _band = new();
        private readonly NetworkVariable<FixedString128Bytes> _nowPlaying = new();
        private readonly NetworkVariable<bool> _encoreAsked = new();

        protected override ThemeNight Theme => ThemeNight.LiveMusic;

        // SERVER
        private readonly List<Performer> _members = new();
        private float _nextSongAt, _encoreUntil;

        private bool Playing => _phase.Value == Phase.Set1 || _phase.Value == Phase.Set2 || _encoreUntil > Time.time && IsServer;
        public override bool ServerCrowdWanted => IsTonight && (_phase.Value == Phase.Set1 || _phase.Value == Phase.Set2);
        public override bool CrowdDances => true;
        public override float Keenness(CustomerType type) => type switch
        {
            CustomerType.Student => 0.7f, CustomerType.Lad => 0.6f, CustomerType.Local => 0.45f,
            CustomerType.Pensioner => 0.2f, _ => 0.4f,
        };

        public override string BoardText => !IsTonight ? null : _phase.Value switch
        {
            Phase.Waiting => Loc.F("<b>LIVE TONIGHT</b>\n<size=26>{0}</size>\n<size=20>from {1}</size>", _band.Value, Clock(set1Hour)),
            Phase.SettingUp => Loc.F("<b>LIVE: {0}</b>\n<size=22>Setting up... on at {1}</size>", _band.Value, Clock(set1Hour)),
            Phase.Set1 or Phase.Set2 => Loc.F("<b>LIVE: {0}</b>\n<size=22>Now: {1}</size>", _band.Value, _nowPlaying.Value),
            Phase.Break => Loc.F("<b>{0}</b>\n<size=22>Back on at {1}</size>", _band.Value, Clock(set2Hour)),
            _ => Loc.F("<b>Thanks for coming!</b>\n<size=22>{0}</size>", _band.Value),
        };

        private static string Clock(float hour)
        {
            int h = Mathf.FloorToInt(hour), m = Mathf.RoundToInt((hour - h) * 60f);
            return Loc.F("{0}{1}pm", (h > 12 ? h - 12 : h), (m > 0 ? $".{m:00}" : ""));
        }

        // ---------------------------------------------------------------- the amp

        public override string GetStagePrompt(PlayerInteractor interactor)
        {
            if (!IsTonight || !Serving) return null;
            return _phase.Value switch
            {
                Phase.Set1 or Phase.Set2 when !_encoreAsked.Value => Loc.T("Ask the band for one more song"),
                Phase.Set1 or Phase.Set2 => Loc.T("~The band's playing"),
                Phase.Break => Loc.T("~The band's on a break"),
                _ => null,
            };
        }

        public override void StageInteract(PlayerInteractor interactor)
        {
            if (IsTonight && Serving && !_encoreAsked.Value) EncoreRpc();
        }

        [Rpc(SendTo.Server)]
        private void EncoreRpc()
        {
            if (_encoreAsked.Value || (_phase.Value != Phase.Set1 && _phase.Value != Phase.Set2)) return;
            _encoreAsked.Value = true;
            _encoreUntil = Time.time + 40f;
            ServerCrowd(true, Loc.T("One more song!"));
            Day.DayClock.Instance?.ServerAnnounce(Loc.F("{0}: \"This one's for the landlord!\"", _band.Value), 3f);
        }

        // ---------------------------------------------------------------- running it (server)

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (!IsTonight)
            {
                if (_phase.Value != Phase.Waiting || _members.Count > 0) ServerReset();
                return;
            }
            if (_band.Value.Length == 0)
            {
                int day = Day.DayClock.Instance != null ? Day.DayClock.Instance.Day : 0;
                _band.Value = new FixedString64Bytes(BandNames[(day * 7 + 3) % BandNames.Length]);
            }

            float hour = Hour;
            Phase want = !Serving && _phase.Value == Phase.Waiting ? Phase.Waiting
                : hour >= endHour ? Phase.Done
                : hour >= set2Hour ? Phase.Set2
                : hour >= break1Hour ? Phase.Break
                : hour >= set1Hour ? Phase.Set1
                : hour >= setUpHour ? Phase.SettingUp
                : Phase.Waiting;
            // An encore runs a little over.
            if (want == Phase.Break && _phase.Value == Phase.Set1 && _encoreUntil > Time.time) want = Phase.Set1;
            if (want == Phase.Done && _phase.Value == Phase.Set2 && _encoreUntil > Time.time) want = Phase.Set2;
            if (!Serving && _phase.Value != Phase.Waiting) want = Phase.Done;

            if (want != _phase.Value) ServerEnter(want);

            if (Playing && Time.time >= _nextSongAt)
            {
                _nextSongAt = Time.time + Random.Range(25f, 40f);
                _nowPlaying.Value = new FixedString128Bytes(SongNames[Random.Range(0, SongNames.Length)]);
                // How's it going down? Cheers between songs, more with a drink in them.
                ServerCrowd(true, Random.value < 0.5f ? Loc.T("Tune!") : Loc.T("Yes! Love this one!"), 8f);
                ServerCrowdMood(0.025f, Loc.T("the band"), 9f);
            }
        }

        private void ServerEnter(Phase phase)
        {
            var old = _phase.Value;
            _phase.Value = phase;
            switch (phase)
            {
                case Phase.SettingUp:
                    ServerSpawnBand();
                    break;
                case Phase.Set1:
                case Phase.Set2:
                    if (_members.Count == 0) ServerSpawnBand();
                    foreach (var p in _members) if (p != null) p.ServerPlay(true);
                    _encoreAsked.Value = false;
                    _nextSongAt = Time.time + 2f;
                    Day.DayClock.Instance?.ServerAnnounce(phase == Phase.Set1 ? Loc.F("{0} are on!", _band.Value) : Loc.F("{0}: second set!", _band.Value), 3f);
                    break;
                case Phase.Break:
                    foreach (var p in _members) if (p != null) p.ServerPlay(false);
                    ServerCrowd(true, "Wa-hey!", 8f);
                    break;
                case Phase.Done:
                    if (old == Phase.Set2) { ServerCrowd(true, "ENCORE!", 8f); ServerCrowdMood(0.05f, Loc.T("a great gig"), 10f); }
                    ServerDespawnBand();
                    break;
            }
        }

        private void ServerReset()
        {
            ServerDespawnBand();
            _phase.Value = Phase.Waiting;
            _band.Value = default;
            _encoreAsked.Value = false;
            _encoreUntil = 0f;
        }

        /// <summary>Singer by the amp's side facing the room, guitar and bass either side, drums at the back.</summary>
        private void ServerSpawnBand()
        {
            if (performerPrefab == null || _members.Count > 0 || Schedule == null || Schedule.Anchor == null) return;
            Vector3 stage = Schedule.StagePosition;
            Vector3 fwd = Schedule.AudienceDirection;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            var spots = new (Performer.Role role, Vector3 offset)[]
            {
                (Performer.Role.Singer, fwd * 0.9f),
                (Performer.Role.Guitar, fwd * 0.6f + right * 1.1f),
                (Performer.Role.Bass, fwd * 0.6f - right * 1.1f),
                (Performer.Role.Drums, -fwd * 0.2f + right * 0.1f),
            };
            int seed = (Day.DayClock.Instance != null ? Day.DayClock.Instance.Day : 0) * 1000;
            foreach (var (role, offset) in spots)
            {
                Vector3 pos = stage + offset;
                // Stay on the floor and inside the room; skip a member there's no room for (not the singer).
                if (UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 0.8f, UnityEngine.AI.NavMesh.AllAreas)) pos = hit.position;
                else if (role != Performer.Role.Singer) continue;
                var go = Instantiate(performerPrefab, pos, Quaternion.LookRotation(fwd, Vector3.up));
                var p = go.GetComponent<Performer>();
                p.ServerSetup(role, seed + (int)role * 97);
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                _members.Add(p);
            }
        }

        private void ServerDespawnBand()
        {
            foreach (var p in _members)
                if (p != null && p.IsSpawned) p.NetworkObject.Despawn(destroy: true);
            _members.Clear();
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) ServerDespawnBand();
            base.OnNetworkDespawn();
        }
    }
}
