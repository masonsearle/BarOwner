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
        public const string SizzleLoop = "Sizzle_Loop", FryerLoop = "Fryer_Loop", OvenLoop = "Oven_Loop";
        public const string PoolStrike = "Pool_Strike", PoolClick = "Pool_Click", PoolPocket = "Pool_Pocket", DartThunk = "Dart_Thunk";
        public const string FruitSpin = "Fruit_Spin", FruitWin = "Fruit_Win";
        public const string CrowdMurmur = "Crowd_Murmur_Loop", CrowdCheer = "Crowd_Cheer", CrowdGroan = "Crowd_Groan", TalkBlip = "Talk_Blip";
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
            s.volume = Mathf.Clamp01(volume);
            s.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            s.maxDistance = maxDistance;
            s.loop = false;
            s.Play();
        }

        /// <summary>A footstep: quiet, close-range, and only on a free voice (never cuts off something that matters).</summary>
        public static void Step(Vector3 position, float volume = 0.3f)
        {
            if (Pool.Count == 0 || (ListenerPosition - position).sqrMagnitude > 10f * 10f) return;
            var clip = Clip(Footstep);
            if (clip == null) return;
            for (int i = 0; i < Pool.Count; i++)
            {
                var s = Pool[(_next + i) % Pool.Count];
                if (s.isPlaying) continue;
                _next = (_next + i + 1) % Pool.Count;
                s.transform.position = position;
                s.clip = clip;
                s.volume = volume * Random.Range(0.8f, 1f);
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
            _ui.PlayOneShot(clip, volume);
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
            s.volume = volume;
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

        /// <summary>Gibberish "speech" while a speech bubble's up: a blip per syllable, pitched for the speaker.</summary>
        public static void Babble(Transform speaker, int syllables, float pitch, float volume = 0.45f)
        {
            if (_runner == null || speaker == null) return;
            if ((ListenerPosition - speaker.position).sqrMagnitude > 9f * 9f) return;
            _runner.StartCoroutine(BabbleRoutine(speaker, Mathf.Clamp(syllables, 2, 14), pitch, volume));
        }

        private static IEnumerator BabbleRoutine(Transform speaker, int syllables, float pitch, float volume)
        {
            for (int i = 0; i < syllables && speaker != null; i++)
            {
                var clip = Clip(TalkBlip);
                if (clip == null) yield break;
                var s = NextVoice();
                s.transform.position = speaker.position + Vector3.up * 1.6f;
                s.clip = clip;
                s.volume = volume * Random.Range(0.7f, 1f);
                s.pitch = pitch * Random.Range(0.88f, 1.15f);
                s.maxDistance = 9f;
                s.loop = false;
                s.Play();
                yield return new WaitForSeconds(Random.Range(0.075f, 0.12f) + (Random.value < 0.15f ? 0.12f : 0f));
            }
        }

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
