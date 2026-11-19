using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BarOwner.UI
{
    public enum AlertKind : byte { Info, Warning, Danger }

    /// <summary>
    /// Local, client-side alerts ("Spillage!", "Trouble!", "Lager's running low"). Anything on any machine can
    /// raise one; <see cref="PubAlertFeed"/> shows them. Duplicate messages within a few seconds are dropped.
    /// </summary>
    public static class PubAlerts
    {
        public static event Action<string, AlertKind> Raised;

        private static readonly Dictionary<string, float> LastShown = new();
        private const float RepeatSeconds = 8f;

        public static void Raise(string message, AlertKind kind = AlertKind.Info)
        {
            if (string.IsNullOrEmpty(message) || !Application.isPlaying) return;
            float now = Time.unscaledTime;
            if (LastShown.TryGetValue(message, out float at) && now - at < RepeatSeconds) return;
            LastShown[message] = now;
            Raised?.Invoke(message, kind);
        }
    }
}
