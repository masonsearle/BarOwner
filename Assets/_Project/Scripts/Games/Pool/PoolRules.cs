using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BarOwner.Games.Pool
{
    public enum PoolState : byte
    {
        Idle = 0,     // nobody playing
        Waiting = 1,  // racked up, waiting for an opponent
        Playing = 2,
        Over = 3,     // someone's won: showing the result for a moment
    }

    /// <summary>Who's on which colour (British pub pool: reds and yellows, then the black).</summary>
    public enum BallGroup : byte { Open = 0, Reds = 1, Yellows = 2 }

    /// <summary>A player or customer in a game.</summary>
    public struct PoolSeat : INetworkSerializable, IEquatable<PoolSeat>
    {
        public const byte Empty = 0, Player = 1, Customer = 2;

        public byte Kind;
        public ulong Id;   // client id for a player, NetworkObjectId for a customer
        public FixedString32Bytes Name;

        public bool IsEmpty => Kind == Empty;
        public bool IsPlayer => Kind == Player;
        public bool IsCustomer => Kind == Customer;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Kind);
            s.SerializeValue(ref Id);
            s.SerializeValue(ref Name);
        }

        public bool Equals(PoolSeat o) => Kind == o.Kind && Id == o.Id && Name.Equals(o.Name);
        public override bool Equals(object obj) => obj is PoolSeat o && Equals(o);
        public override int GetHashCode() => (int)Id ^ Kind;
    }

    /// <summary>
    /// The table's geometry, in the table's local space (x along the length, z across, origin on the floor under
    /// the middle of the cloth). A 7 ft-ish pub table with slightly chunky balls.
    /// </summary>
    public static class PoolRules
    {
        public const int BallCount = 16;      // 0 cue, 1-7 reds, 8-14 yellows, 15 black
        public const int Cue = 0, Black = 15;
        public const float BallRadius = 0.028f;
        public const float ClothY = 0.815f;   // top of the cloth
        public const float BallY = ClothY + BallRadius;
        public const float HalfLength = 1.125f;
        public const float HalfWidth = 0.575f;
        public const float HeadSpotX = -0.56f; // the cue ball starts here (and comes back here after going in)
        public const float FootSpotX = 0.56f;  // the front ball of the rack
        public const float MaxShotSpeed = 5.5f;
        public const float MinShotSpeed = 0.35f;
        public const float Deceleration = 0.42f; // m/s² of rolling friction on the cloth
        public const float StopSpeed = 0.02f;

        public static readonly Vector2[] Pockets =
        {
            new(-HalfLength, -HalfWidth), new(0f, -HalfWidth - 0.015f), new(HalfLength, -HalfWidth),
            new(-HalfLength, HalfWidth), new(0f, HalfWidth + 0.015f), new(HalfLength, HalfWidth),
        };

        public static float PocketRadius(int pocket) => pocket == 1 || pocket == 4 ? 0.062f : 0.07f;

        public static BallGroup GroupOf(int ball) => ball >= 1 && ball <= 7 ? BallGroup.Reds : ball >= 8 && ball <= 14 ? BallGroup.Yellows : BallGroup.Open;
        public static BallGroup Other(BallGroup g) => g == BallGroup.Reds ? BallGroup.Yellows : g == BallGroup.Yellows ? BallGroup.Reds : BallGroup.Open;
        public static string GroupName(BallGroup g) => g == BallGroup.Reds ? "reds" : g == BallGroup.Yellows ? "yellows" : "open table";

        public static Color BallColour(int ball) => ball == Cue ? new Color(0.96f, 0.95f, 0.9f)
            : ball == Black ? new Color(0.05f, 0.05f, 0.05f)
            : ball <= 7 ? new Color(0.85f, 0.1f, 0.08f) : new Color(0.98f, 0.8f, 0.1f);

        /// <summary>The rack: a triangle pointing at the head with its front ball on the foot spot, black in the middle of the third row.</summary>
        public static Vector2[] RackPositions()
        {
            var p = new Vector2[BallCount];
            p[Cue] = new Vector2(HeadSpotX, 0f);
            // Rows of 1..5 balls going away from the cue ball; mix the colours, black in the middle of row 3.
            int[] order = { 1, 8, 2, 9, 15, 10, 3, 11, 4, 12, 5, 13, 6, 14, 7 };
            float d = BallRadius * 2f + 0.0006f;
            int k = 0;
            for (int row = 0; row < 5; row++)
                for (int j = 0; j <= row; j++)
                    p[order[k++]] = new Vector2(FootSpotX + row * d * 0.8660254f, (j - row * 0.5f) * d);
            return p;
        }
    }
}
