using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Audio
{
    /// <summary>
    /// Fire-and-forget sound effects from a pool of audio sources (no allocations per sound). Call it on every
    /// machine from things everyone sees (RPCs, synced state), never only on the server.
    /// <code>Sfx.At(Sfx.GlassSetDown, pos);  Sfx.Ui(Sfx.Click);  var loop = Sfx.Loop(Sfx.PourLoop, tap.transform);</code>
    /// </summary>
    public static class Sfx
    {
        // Names in Audio/SFX (variants _1.._n are picked at random).
        public const string GlassSetDown = "Glass_SetDown", GlassPickup = "Glass_Pickup", GlassCheers = "Glass_Cheers", GlassSmash = "Glass_Smash";
        public const string PourLoop = "Pour_Loop", TapPull = "Tap_Pull", KegThud = "Keg_Thud", KegConnect = "Keg_Connect", Thud = "Thud";
        public const string CashNote = "Cash_Note", Coins = "Coins", TillRing = "Till_Ring", ServiceBell = "Service_Bell", LightSwitch = "Light_Switch";
        public const string Footstep = "Footstep_Wood", DoorClose = "Door_Close", Flush = "Toilet_Flush", WaterLoop = "Water_Loop", Shove = "Shove";
        public const string SizzleLoop = "Sizzle_Loop", FryerLoop = "Fryer_Loop", OvenLoop = "Oven_Loop", FireLoop = "Fire_Loop";
        public const string PoolStrike = "Pool_Strike", PoolClick = "Pool_Click", PoolPocket = "Pool_Pocket", DartThunk = "Dart_Thunk";
        public const string FruitSpin = "Fruit_Spin", FruitWin = "Fruit_Win";
        public const string CrowdMurmur = "Crowd_Murmur_Loop", CrowdCheer = "Crowd_Cheer", CrowdGroan = "Crowd_Groan";
        public const string VoiceMale = "Voice_M", VoiceFemale = "Voice_F", Plate = "Plate", FootstepOutside = "Footstep_Outside", DoorOpen = "Door_Open";
        public const string RoomTone = "Room_Tone_Loop", Street = "Street_Loop";
        public const string Click = "UI_Click", Open = "UI_Open", Close = "UI_Close", Text = "UI_Text", Swipe = "UI_Swipe", Hired = "UI_Hired";

        private const int Voices = 28;
        private static SfxLibrary _library;
        private static readonly List<AudioSource> Pool = new();
        private static AudioSource _ui;
        private static int _next;
        private static readonly Dictionary<string, (float at, Vector3 pos)> LastPlayed = new();
        private static MonoBehaviour _runner;

        /// <summary>Called by the AudioDirector in the scene.</summary>
        public static void Init(SfxLibrary library, MonoBehaviour runner)
        {
            _library = library;
            _runner = runner;
            Pool.Clear();
            for (int i = 0; i < Voices; i++)
            {
                var go = new GameObject($"Sfx_{i}");
                go.transform.SetParent(runner.transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                Spatial(s, 1.2f, 22f);
                Pool.Add(s);
            }
            _ui = runner.gameObject.AddComponent<AudioSource>();
            _ui.playOnAwake = false;
            _ui.spatialBlend = 0f;
            _ui.ignoreListenerPause = true;
        }

        public static AudioClip Clip(string name) => _library != null ? _library.Pick(name) : null;

        /// <summary>A 3D one-shot at a point. Skipped if nobody could hear it, or if the same sound just played right there.</summary>
        public static void At(string name, Vector3 position, float volume = 1f, float pitchJitter = 0.06f, float maxDistance = 22f, float minGap = 0.05f)
            => At(Clip(name), position, volume, pitchJitter, maxDistance, minGap, name);

        public static void At(AudioClip clip, Vector3 position, float volume = 1f, float pitchJitter = 0.06f, float maxDistance = 22f, float minGap = 0.05f, string key = null)
        {
            if (clip == null || Pool.Count == 0) return;
            var listener = ListenerPosition;
            if ((listener - position).sqrMagnitude > maxDistance * maxDistance) return;
            key ??= clip.name;
            if (minGap > 0f && LastPlayed.TryGetValue(key, out var last) && Time.unscaledTime - last.at < minGap && (last.pos - position).sqrMagnitude < 9f) return;
            LastPlayed[key] = (Time.unscaledTime, position);

            var s = NextVoice();
            s.transform.position = position;
            s.clip = clip;
            s.volume = Mathf.Clamp01(volume) * UI.GameSettings.EffectsVolume;
            s.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            s.maxDistance = maxDistance;
            s.loop = false;
            s.Play();
        }

        /// <summary>A footstep: quiet, close-range, and only on a free voice (never cuts off something that matters).</summary>
        public static void Step(Vector3 position, float volume = 0.3f)
        {
            if (Pool.Count == 0 || (ListenerPosition - position).sqrMagnitude > 10f * 10f) return;
            // Boards indoors, pavement and paths outside.
            var clip = Clip(Building.PubZones.IsIndoorOpen(position + Vector3.up) ? Footstep : FootstepOutside) ?? Clip(Footstep);
            if (clip == null) return;
            for (int i = 0; i < Pool.Count; i++)
            {
                var s = Pool[(_next + i) % Pool.Count];
                if (s.isPlaying) continue;
                _next = (_next + i + 1) % Pool.Count;
                s.transform.position = position;
                s.clip = clip;
                s.volume = volume * Random.Range(0.8f, 1f) * UI.GameSettings.EffectsVolume;
                s.pitch = Random.Range(0.9f, 1.1f);
                s.maxDistance = 10f;
                s.loop = false;
                s.Play();
                return;
            }
        }

        /// <summary>A 3D one-shot a moment from now (a dart landing after its flight).</summary>
        public static void AtDelayed(string name, Vector3 position, float delay, float volume = 1f)
        {
            if (_runner == null) return;
            _runner.StartCoroutine(Delayed(name, position, delay, volume));
        }

        private static IEnumerator Delayed(string name, Vector3 position, float delay, float volume)
        {
            yield return new WaitForSeconds(delay);
            At(name, position, volume);
        }

        /// <summary>A flat (2D) sound for UI.</summary>
        public static void Ui(string name, float volume = 0.8f) => Ui(Clip(name), volume);

        public static void Ui(AudioClip clip, float volume = 0.8f)
        {
            if (clip == null || _ui == null) return;
            _ui.PlayOneShot(clip, volume * UI.GameSettings.EffectsVolume);
        }

        /// <summary>A looping 3D source on a transform (pours, sizzles): enable/disable it, or set its volume.</summary>
        public static AudioSource Loop(string name, Transform parent, float volume = 1f, float maxDistance = 14f)
        {
            var clip = Clip(name);
            if (clip == null || parent == null) return null;
            var s = parent.gameObject.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = true;
            s.playOnAwake = false;
            s.volume = volume * UI.GameSettings.EffectsVolume;
            Spatial(s, 1f, maxDistance);
            s.time = Random.Range(0f, clip.length); // two fryers don't bubble in step
            return s;
        }

        /// <summary>Start or stop a loop made with <see cref="Loop"/> (null-safe).</summary>
        public static void SetPlaying(AudioSource loop, bool on)
        {
            if (loop == null) return;
            if (on && !loop.isPlaying) loop.Play();
            else if (!on && loop.isPlaying) loop.Stop();
        }

        // Who's mid-sentence (so one person never talks over themselves).
        private static readonly Dictionary<int, float> SpeakingUntil = new();

        /// <summary>
        /// Someone says something: a line of pub chatter in a man's or woman's voice, pitched for that person (the
        /// same person always sounds the same), heard from their head. Returns false if they're already talking
        /// or out of earshot.
        /// </summary>
        public static bool Voice(Transform speaker, bool female, float pitch, float volume = 0.5f, float maxDistance = 12f)
        {
            if (speaker == null || Pool.Count == 0) return false;
            Vector3 head = speaker.position + Vector3.up * 1.6f;
            if ((ListenerPosition - head).sqrMagnitude > maxDistance * maxDistance) return false;
            int id = speaker.GetInstanceID();
            if (SpeakingUntil.TryGetValue(id, out float until) && Time.unscaledTime < until) return false;
            var clip = Clip(female ? VoiceFemale : VoiceMale);
            if (clip == null) return false;
            var s = NextVoice();
            s.transform.position = head;
            s.clip = clip;
            s.volume = volume * UI.GameSettings.VoicesVolume;
            s.pitch = pitch * Random.Range(0.98f, 1.02f);
            s.maxDistance = maxDistance;
            s.loop = false;
            s.Play();
            SpeakingUntil[id] = Time.unscaledTime + clip.length / Mathf.Max(0.5f, s.pitch) + 0.2f;
            if (SpeakingUntil.Count > 200) SpeakingUntil.Clear();
            return true;
        }

        /// <summary>A voice pitch for someone, from their name: the same person always sounds the same.</summary>
        public static float PitchFor(string name) => 0.88f + 0.24f * (Mathf.Abs(Characters.NpcNames.StableHash(name ?? "")) % 1000) / 1000f;

        private static AudioSource NextVoice()
        {
            // Prefer a free voice; otherwise steal the oldest.
            for (int i = 0; i < Pool.Count; i++)
            {
                var s = Pool[(_next + i) % Pool.Count];
                if (!s.isPlaying) { _next = (_next + i + 1) % Pool.Count; return s; }
            }
            var steal = Pool[_next];
            _next = (_next + 1) % Pool.Count;
            return steal;
        }

        private static void Spatial(AudioSource s, float min, float max)
        {
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = min;
            s.maxDistance = max;
            s.dopplerLevel = 0f;
            s.spread = 40f;
        }

        public static Vector3 ListenerPosition
        {
            get
            {
                var cam = Camera.main;
                return cam != null ? cam.transform.position : Vector3.zero;
            }
        }
    }
}
