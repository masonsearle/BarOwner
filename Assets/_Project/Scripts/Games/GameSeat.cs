using System;
using Unity.Collections;
using Unity.Netcode;

namespace BarOwner.Games
{
    /// <summary>A player or customer in a minigame (pool, darts...).</summary>
    public struct GameSeat : INetworkSerializable, IEquatable<GameSeat>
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

        public bool Equals(GameSeat o) => Kind == o.Kind && Id == o.Id && Name.Equals(o.Name);
        public override bool Equals(object obj) => obj is GameSeat o && Equals(o);
        public override int GetHashCode() => (int)Id ^ Kind;
    }
}
