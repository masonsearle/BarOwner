using System.Collections.Generic;
using UnityEngine;

namespace BarOwner.Bar
{
    public enum BarFixtureKind : byte
    {
        Tap = 0,
        Till = 1,
        GlassRack = 2,
        Sink = 3,
        Glasswasher = 4,
    }

    /// <summary>
    /// Something that sits on top of a bar piece: a tap, the till, a glass rack or the sink. Moves and
    /// sells with the piece under it. Staff use the piece's staff point to work it.
    /// </summary>
    public class BarFixture : MonoBehaviour
    {
        public static readonly List<BarFixture> All = new();

        [SerializeField] private BarFixtureKind kind;

        public BarFixtureKind Kind => kind;
        public BarPiece Host => BarPiece.At(transform.position, 0.25f);
        public Vector3 StaffPoint => Host != null ? Host.StaffPosition : transform.position;

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        /// <summary>Taps and tills go on the counter; racks, sinks and glasswashers go on either.</summary>
        public static bool Fits(BarFixtureKind kind, BarPiece host) =>
            host != null && (host.IsCounter || kind == BarFixtureKind.GlassRack || kind == BarFixtureKind.Sink || kind == BarFixtureKind.Glasswasher);
    }
}
