using System;
using Unity.Collections;
using Unity.Netcode;
using BarOwner.Localization;

namespace BarOwner.Staff
{
    /// <summary>What a text from a member of staff is about (decides the reply buttons).</summary>
    public enum TextKind : byte
    {
        Info = 0,       // nothing to answer ("finally here", "I quit")
        Late = 1,       // running late: info
        CantCome = 2,   // sick / no-show: [Find cover] [OK]
        DayOff = 3,     // asking for a day off: [Take it off] [Need you in]
        Raise = 4,      // wants a pay rise: [Pay it] [Not now]
        Cover = 5,      // a colleague answering a cover request: info
        Reply = 6,      // (unused as a kind; replies live on the text itself)
    }

    /// <summary>
    /// One text on the pub phone (shared by everyone in co-op: it's the landlord's phone). Server writes, clients
    /// read and answer with StaffManager.RequestTextReplyRpc. State 0 = waiting for an answer, 1/2 = answered with
    /// the first/second option, 3 = nothing to answer.
    /// </summary>
    public struct PhoneText : INetworkSerializable, IEquatable<PhoneText>
    {
        public int Id;
        public int StaffId;
        public FixedString32Bytes From;
        public FixedString128Bytes Body;
        public FixedString64Bytes Answer;   // what you sent back (shown as your bubble)
        public byte Kind;                   // TextKind
        public byte State;
        public int Day;
        public ushort Minute;               // game clock minute of the day it arrived
        public byte Weekday;                // the day it's about (day off / cover)

        public TextKind TextKind => (TextKind)Kind;
        public bool NeedsAnswer => State == 0;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Id);
            s.SerializeValue(ref StaffId);
            s.SerializeValue(ref From);
            s.SerializeValue(ref Body);
            s.SerializeValue(ref Answer);
            s.SerializeValue(ref Kind);
            s.SerializeValue(ref State);
            s.SerializeValue(ref Day);
            s.SerializeValue(ref Minute);
            s.SerializeValue(ref Weekday);
        }

        public bool Equals(PhoneText o) =>
            Id == o.Id && StaffId == o.StaffId && From.Equals(o.From) && Body.Equals(o.Body) && Answer.Equals(o.Answer)
            && Kind == o.Kind && State == o.State && Day == o.Day && Minute == o.Minute && Weekday == o.Weekday;

        public override bool Equals(object obj) => obj is PhoneText o && Equals(o);
        public override int GetHashCode() => Id;

        /// <summary>The two reply buttons for a text that wants an answer (null = no buttons).</summary>
        public static (string a, string b)? Options(TextKind kind) => kind switch
        {
            TextKind.CantCome => (Loc.T("Find someone to cover"), Loc.T("OK, get well soon")),
            TextKind.DayOff => (Loc.T("Sure, take it off"), Loc.T("Sorry, need you in")),
            TextKind.Raise => (Loc.T("Fair enough, pay it"), Loc.T("Not right now")),
            _ => null,
        };
    }

    /// <summary>What staff text about, in their own words.</summary>
    public static class StaffTextLines
    {
        public static readonly string[] Late =
        {
            Loc.T("Running about {0} mins late, sorry boss!! Bus didn't turn up"), Loc.T("Gonna be {0} mins late, car's making a noise"),
            Loc.T("Overslept. On my way, {0} mins max x"), Loc.T("Stuck in traffic, about {0} mins. Sorry!!"), Loc.T("{0} mins late sorry, had to drop the kids off"),
        };

        public static readonly string[] DayOffReasons =
        {
            Loc.T("Got a wedding"), Loc.T("It's my mum's 60th"), Loc.T("Got tickets for a gig"), Loc.T("Hospital appointment"), Loc.T("My mate's stag do"),
            Loc.T("Moving house"), Loc.T("Kid's school play"), Loc.T("Driving test!!"), Loc.T("Family thing, sorry"),
        };

        public static readonly string[] CoverYes =
        {
            Loc.T("Yeah go on, I'll be in soon"), Loc.T("Ugh fine. Be there in a bit"), Loc.T("No worries boss, on my way"), Loc.T("You owe me one! Coming in"),
        };

        public static readonly string[] CoverNo =
        {
            Loc.T("Can't today sorry"), Loc.T("I'm out of town, sorry!"), Loc.T("Not a chance, I'm knackered"), Loc.T("Sorry, got the kids"), Loc.T("(read 11:42)"),
        };

        public static readonly string[] Arrived = { Loc.T("Here now! Sorry again"), Loc.T("Made it, sorry sorry"), Loc.T("In now, traffic was MENTAL") };
    }
}
