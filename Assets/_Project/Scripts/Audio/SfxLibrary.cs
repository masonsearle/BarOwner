using System;
using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Audio
{
    /// <summary>
    /// Every sound effect by name (Audio/SfxLibrary.asset, filled by the scene builder from Audio/SFX). Numbered
    /// files (Glass_SetDown_1, _2, _3) are variants of one sound and get picked at random.
    /// </summary>
    [CreateAssetMenu(menuName = "BarOwner/Sfx Library", fileName = "SfxLibrary")]
    public class SfxLibrary : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string name;
            public AudioClip[] clips;
        }

        public List<Entry> entries = new();

        private Dictionary<string, AudioClip[]> _lookup;

        public AudioClip Pick(string name)
        {
            if (_lookup == null)
            {
                _lookup = new Dictionary<string, AudioClip[]>();
                foreach (var e in entries)
                    if (e != null && !string.IsNullOrEmpty(e.name) && e.clips != null && e.clips.Length > 0) _lookup[e.name] = e.clips;
            }
            if (name == null || !_lookup.TryGetValue(name, out var clips)) return null;
            return clips.Length == 1 ? clips[0] : clips[UnityEngine.Random.Range(0, clips.Length)];
        }

        /// <summary>"Glass_SetDown_2" → "Glass_SetDown"; anything without a trailing number is its own name.</summary>
        public static string BaseName(string file)
        {
            int us = file.LastIndexOf('_');
            return us > 0 && int.TryParse(file.Substring(us + 1), out _) ? file.Substring(0, us) : file;
        }
    }
}
