using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Bar
{
    /// <summary>
    /// A drink's id. 1–3 are the pub's starting drinks (and the cellar's three lines are numbered the same);
    /// the landlord's own drinks get 4 and up (see <see cref="DrinkRecipe"/>). 0 is nothing, 255 is slops.
    /// The named values are kept so older saves and the builders still line up.
    /// </summary>
    public enum DrinkType : byte
    {
        None = 0,
        Lager = 1,
        Bitter = 2,
        Cider = 3,
        Mixed = 254, // a glass with spirits/mixer in that isn't (yet) one of the pub's mixed drinks
        Slops = 255, // two drinks mixed in one glass. Nobody's paying for that.
    }

    /// <summary>What kind of drink it is: sets its colour, head, cost, the strength range and who likes it.</summary>
    public enum DrinkStyle : byte
    {
        Lager = 0,
        PaleAle = 1,
        Ipa = 2,
        Bitter = 3,
        Stout = 4,
        Cider = 5,
        Spirit = 6, // spirits and mixers from the optics (GDD M27 phase 3): DrinkRecipe.Mix says what's in it
    }

    /// <summary>How it's served: draught from a tap on a cellar line, or a bottle from a bar fridge poured into a glass.</summary>
    public enum DrinkServe : byte { Draught = 0, Bottle = 1, Mixed = 2 }

    /// <summary>
    /// One of the pub's drinks (GDD M27): the landlord names it, picks a style and a strength, and sets the price.
    /// Style and strength are fixed once it's brewed (they set the keg's cost); the name and price can change.
    /// Synced to everyone in <see cref="Economy.PubLedger"/>'s drinks list.
    /// </summary>
    public struct DrinkRecipe : INetworkSerializable, IEquatable<DrinkRecipe>
    {
        public byte Id;
        public FixedString32Bytes Name;
        public DrinkStyle Style;
        public DrinkServe Serve;
        /// <summary>Strength in tenths of a percent (42 = 4.2% ABV).</summary>
        public byte AbvTenths;
        public int PricePence;
        /// <summary>Taken off the menu: no more kegs can be ordered and customers stop asking (what's left still pours).</summary>
        public bool Retired;
        /// <summary>Mixed drinks: what's in it (a packed <see cref="MixSpec"/>); 0 otherwise.</summary>
        public ushort Mix;

        public MixSpec MixSpec => MixSpec.Unpack(Mix);
        public float Abv => AbvTenths / 10f;
        public DrinkType Type => (DrinkType)Id;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Id);
            s.SerializeValue(ref Name);
            s.SerializeValue(ref Style);
            s.SerializeValue(ref Serve);
            s.SerializeValue(ref AbvTenths);
            s.SerializeValue(ref PricePence);
            s.SerializeValue(ref Retired);
            s.SerializeValue(ref Mix);
        }

        public bool Equals(DrinkRecipe o) => Id == o.Id && Name.Equals(o.Name) && Style == o.Style && Serve == o.Serve
                                             && AbvTenths == o.AbvTenths && PricePence == o.PricePence && Retired == o.Retired && Mix == o.Mix;
    }

    /// <summary>
    /// The drinks catalogue: names, colours, strength, what they cost the pub and what punters expect to pay.
    /// Looks drinks up in the pub's synced list; falls back to the three starting drinks before it's spawned.
    /// </summary>
    public static class Drinks
    {
        /// <summary>The cellar has three lines (1–3); each feeds the tap of the same number.</summary>
        public const int Lines = 3;
        public const int MaxNameLength = 24;
        public const int MaxDrinks = 24;

        /// <summary>The line numbers as ids (taps and cellar sockets are numbered like the starting drinks).</summary>
        public static readonly DrinkType[] LineIds = { DrinkType.Lager, DrinkType.Bitter, DrinkType.Cider };

        public static readonly DrinkStyle[] Styles = { DrinkStyle.Lager, DrinkStyle.PaleAle, DrinkStyle.Ipa, DrinkStyle.Bitter, DrinkStyle.Stout, DrinkStyle.Cider };

        /// <summary>The pub's three drinks on a new pub (and for older saves).</summary>
        public static DrinkRecipe Default(DrinkType id) => id switch
        {
            DrinkType.Lager => Make(1, "Lager", DrinkStyle.Lager, 40, 450),
            DrinkType.Bitter => Make(2, "Bitter", DrinkStyle.Bitter, 38, 420),
            DrinkType.Cider => Make(3, "Cider", DrinkStyle.Cider, 45, 480),
            _ => default,
        };

        public static DrinkRecipe Make(byte id, string name, DrinkStyle style, int abvTenths, int price, DrinkServe serve = DrinkServe.Draught) => new()
        {
            Id = id, Name = new FixedString32Bytes(Clean(name)), Style = style, Serve = serve,
            AbvTenths = (byte)Mathf.Clamp(abvTenths, 1, 255), PricePence = price,
        };

        /// <summary>A mixed drink (spirits from the optics).</summary>
        public static DrinkRecipe MakeMixed(byte id, string name, MixSpec mix, int price) => new()
        {
            Id = id, Name = new FixedString32Bytes(Clean(name)), Style = DrinkStyle.Spirit, Serve = DrinkServe.Mixed,
            AbvTenths = (byte)Spirits.AbvTenths(mix), PricePence = price > 0 ? price : Spirits.GoingRatePence(mix), Mix = mix.Pack(),
        };

        public static bool IsMixed(DrinkType id) => id == DrinkType.Mixed || TryGet(id, out var r) && r.Serve == DrinkServe.Mixed;

        public static MixSpec MixOf(DrinkType id) => TryGet(id, out var r) && r.Serve == DrinkServe.Mixed ? r.MixSpec : default;

        /// <summary>The pub's (non-retired) mixed drink with exactly this in it, or Mixed if there isn't one.</summary>
        public static DrinkType MatchMix(MixSpec mix)
        {
            foreach (var r in All)
                if (r.Serve == DrinkServe.Mixed && !r.Retired && r.MixSpec.Equals(mix)) return r.Type;
            return DrinkType.Mixed;
        }

        // ---------------------------------------------------------------- lookups

        /// <summary>Where the synced list lives (set by PubLedger).</summary>
        internal static Func<DrinkType, (bool found, DrinkRecipe recipe)> Lookup;
        internal static Func<IReadOnlyList<DrinkRecipe>> ListSource;
        private static readonly List<DrinkRecipe> DefaultsList = new() { Default(DrinkType.Lager), Default(DrinkType.Bitter), Default(DrinkType.Cider) };
        private static readonly Dictionary<DrinkType, string> NameCache = new();

        /// <summary>Every drink the pub has made (retired ones too).</summary>
        public static IReadOnlyList<DrinkRecipe> All => ListSource?.Invoke() ?? DefaultsList;

        public static bool TryGet(DrinkType id, out DrinkRecipe recipe)
        {
            if (Lookup != null)
            {
                var (found, r) = Lookup(id);
                if (found) { recipe = r; return true; }
            }
            recipe = Default(id);
            return recipe.Id != 0;
        }

        /// <summary>Forget cached names (the list changed).</summary>
        internal static void Invalidate() => NameCache.Clear();

        public static string Name(DrinkType id)
        {
            if (id == DrinkType.Slops) return Loc.T("Slops");
            if (id == DrinkType.None) return Loc.T("Nothing");
            if (id == DrinkType.Mixed) return Loc.T("a mixed drink");
            if (NameCache.TryGetValue(id, out var cached)) return cached;
            string name = TryGet(id, out var r) ? r.Name.ToString() : Loc.T("Mystery ale");
            // The three starting drinks keep their translated names until someone renames them.
            if (r.Id >= 1 && r.Id <= 3 && name == Default(id).Name.ToString()) name = Loc.T(name);
            NameCache[id] = name;
            return name;
        }

        /// <summary>
        /// The name inside a sentence: "a pint of lager", but a drink the landlord named keeps its capitals
        /// ("a pint of Landlord's Revenge").
        /// </summary>
        public static string NameInText(DrinkType id)
        {
            string name = Name(id);
            bool own = TryGet(id, out var r) && !(r.Id >= 1 && r.Id <= 3 && r.Name.ToString() == Default(id).Name.ToString());
            return own ? name : name.ToLowerInvariant();
        }

        public static DrinkStyle StyleOf(DrinkType id) => TryGet(id, out var r) ? r.Style : DrinkStyle.Lager;
        public static float Abv(DrinkType id) => TryGet(id, out var r) ? r.Abv : 4f;

        /// <summary>"Golden Lager (lager, 4.2%)".</summary>
        public static string Describe(DrinkType id) => TryGet(id, out var r)
            ? r.Serve == DrinkServe.Mixed ? Loc.F("{0} ({1})", Name(id), Spirits.Describe(r.MixSpec)) : Loc.F("{0} ({1}{2}, {3:0.0}%)", Name(id), r.Serve == DrinkServe.Bottle ? Loc.T("bottled ") : "", StyleName(r.Style).ToLowerInvariant(), r.Abv) : Name(id);

        public static string StyleName(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => Loc.T("Lager"),
            DrinkStyle.PaleAle => Loc.T("Pale ale"),
            DrinkStyle.Ipa => Loc.T("IPA"),
            DrinkStyle.Bitter => Loc.T("Bitter"),
            DrinkStyle.Stout => Loc.T("Stout"),
            DrinkStyle.Cider => Loc.T("Cider"),
            DrinkStyle.Spirit => Loc.T("Spirits"),
            _ => s.ToString(),
        };

        // ---------------------------------------------------------------- the look of it

        public static Color StyleColour(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => new Color(0.98f, 0.72f, 0.12f, 0.92f),
            DrinkStyle.PaleAle => new Color(0.9f, 0.55f, 0.12f, 0.93f),
            DrinkStyle.Ipa => new Color(0.82f, 0.45f, 0.1f, 0.94f),
            DrinkStyle.Bitter => new Color(0.55f, 0.26f, 0.08f, 0.95f),
            DrinkStyle.Stout => new Color(0.09f, 0.05f, 0.03f, 0.98f),
            DrinkStyle.Cider => new Color(0.95f, 0.85f, 0.4f, 0.9f),
            _ => new Color(0.8f, 0.6f, 0.2f, 0.9f),
        };

        public static Color LiquidColour(DrinkType id)
        {
            if (id == DrinkType.Slops) return new Color(0.4f, 0.33f, 0.2f, 0.95f);
            if (id == DrinkType.None) return Color.clear;
            if (TryGet(id, out var r) && r.Serve == DrinkServe.Mixed) return Spirits.Colour(r.MixSpec);
            return StyleColour(StyleOf(id));
        }

        /// <summary>The keg's band (a solid, brighter version of the drink).</summary>
        public static Color BandColour(DrinkType id) => id == DrinkType.None ? Color.grey : StyleOf(id) switch
        {
            DrinkStyle.Lager => new Color(0.95f, 0.75f, 0.15f),
            DrinkStyle.PaleAle => new Color(0.95f, 0.5f, 0.15f),
            DrinkStyle.Ipa => new Color(0.85f, 0.3f, 0.15f),
            DrinkStyle.Bitter => new Color(0.5f, 0.22f, 0.08f),
            DrinkStyle.Stout => new Color(0.12f, 0.1f, 0.1f),
            DrinkStyle.Cider => new Color(0.35f, 0.65f, 0.2f),
            DrinkStyle.Spirit => Spirits.BottleColour(MixOf(id).Spirit) * 0.9f + new Color(0.1f, 0.1f, 0.1f, 1f),
            _ => Color.grey,
        };

        /// <summary>Thickness of the foam head as a fraction of glass height (stout's is a creamy one).</summary>
        public static float HeadAmount(DrinkType id) => id == DrinkType.None || id == DrinkType.Slops || IsMixed(id) ? 0f : StyleOf(id) switch
        {
            DrinkStyle.Lager => 0.06f,
            DrinkStyle.PaleAle => 0.05f,
            DrinkStyle.Ipa => 0.05f,
            DrinkStyle.Bitter => 0.05f,
            DrinkStyle.Stout => 0.08f,
            DrinkStyle.Cider => 0.015f,
            _ => 0.04f,
        };

        // ---------------------------------------------------------------- money and strength

        /// <summary>Strength range a style can be brewed at (tenths of a percent).</summary>
        public static (int min, int max) AbvRange(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => (34, 60),
            DrinkStyle.PaleAle => (35, 55),
            DrinkStyle.Ipa => (50, 75),
            DrinkStyle.Bitter => (32, 50),
            DrinkStyle.Stout => (38, 70),
            DrinkStyle.Cider => (40, 80),
            DrinkStyle.Spirit => (1, 255),
            _ => (35, 60),
        };

        /// <summary>A sensible starting strength for a new drink of this style.</summary>
        public static int TypicalAbv(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => 40, DrinkStyle.PaleAle => 42, DrinkStyle.Ipa => 55, DrinkStyle.Bitter => 38,
            DrinkStyle.Stout => 42, DrinkStyle.Cider => 45, _ => 40,
        };

        // What a pint costs the pub, and what punters reckon it's worth, at the typical strength; stronger costs more.
        private static int StyleCostPence(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => 275, DrinkStyle.PaleAle => 265, DrinkStyle.Ipa => 320, DrinkStyle.Bitter => 250,
            DrinkStyle.Stout => 285, DrinkStyle.Cider => 300, _ => 275,
        };

        private static int StyleRatePence(DrinkStyle s) => s switch
        {
            DrinkStyle.Lager => 450, DrinkStyle.PaleAle => 440, DrinkStyle.Ipa => 520, DrinkStyle.Bitter => 420,
            DrinkStyle.Stout => 470, DrinkStyle.Cider => 480, _ => 450,
        };

        /// <summary>What one pint costs the pub (pence): the style's base plus 35p for every 1% stronger than typical.</summary>
        public static int PintCostPence(DrinkStyle s, int abvTenths) =>
            Mathf.Max(80, StyleCostPence(s) + Mathf.RoundToInt((abvTenths - TypicalAbv(s)) * 3.5f));

        /// <summary>Price of a full 20-pint keg (pence).</summary>
        public static int KegPricePence(DrinkStyle s, int abvTenths) => Mathf.RoundToInt(PintCostPence(s, abvTenths) * Keg.Capacity / 50f) * 50;

        public static int KegPricePence(DrinkType id) => TryGet(id, out var r) ? KegPricePence(r.Style, r.AbvTenths) : 0;

        /// <summary>The going rate punters expect (pence, to 10p): the style's rate plus 60p per 1% over typical.</summary>
        public static int GoingRatePence(DrinkStyle s, int abvTenths) =>
            Mathf.Max(150, Mathf.RoundToInt((StyleRatePence(s) + (abvTenths - TypicalAbv(s)) * 6f) / 10f) * 10);

        public static int GoingRatePence(DrinkType id) => !TryGet(id, out var r) ? 0
            : r.Serve == DrinkServe.Mixed ? Spirits.GoingRatePence(r.MixSpec) : GoingRatePence(r.Style, r.AbvTenths, r.Serve);

        /// <summary>A bottle (330 ml) goes for about 85% of a pint.</summary>
        public static int GoingRatePence(DrinkStyle s, int abvTenths, DrinkServe serve) =>
            serve == DrinkServe.Bottle ? Mathf.RoundToInt(GoingRatePence(s, abvTenths) * 0.085f) * 10 : GoingRatePence(s, abvTenths);

        // ---------------------------------------------------------------- bottles (GDD M27 phase 2)

        public const int CrateSize = 24;

        public static bool IsBottled(DrinkType id) => TryGet(id, out var r) && r.Serve == DrinkServe.Bottle;

        /// <summary>What a bottle costs the pub: three quarters of a pint's cost.</summary>
        public static int BottleCostPence(DrinkStyle s, int abvTenths) => Mathf.RoundToInt(PintCostPence(s, abvTenths) * 0.75f);

        /// <summary>A crate of 24 bottles (pence, to 50p).</summary>
        public static int CratePricePence(DrinkStyle s, int abvTenths) => Mathf.RoundToInt(BottleCostPence(s, abvTenths) * CrateSize / 50f) * 50;

        public static int CratePricePence(DrinkType id) => TryGet(id, out var r) ? CratePricePence(r.Style, r.AbvTenths) : 0;

        /// <summary>Bottles of it in the fridges (synced on the pub's ledger).</summary>
        public static int BottlesOf(DrinkType id) => Economy.PubLedger.Instance != null ? Economy.PubLedger.Instance.BottleCount(id) : 0;

        /// <summary>Old name: the going rate (the price customers compare yours against).</summary>
        public static int PricePence(DrinkType id) => GoingRatePence(id);

        /// <summary>How much a pint gets you drunk compared with an ordinary 4.2% pint.</summary>
        public static float Strength(DrinkType id) => id == DrinkType.Slops ? 1f
            : TryGet(id, out var r) && r.Serve == DrinkServe.Mixed ? Spirits.Strength(r.MixSpec) : Mathf.Clamp(Abv(id) / 4.2f, 0.5f, 2.2f);

        /// <summary>Can the pub make this mixed drink right now (a spirits bar and enough of the spirit)?</summary>
        public static bool CanMix(DrinkType id)
        {
            if (!TryGet(id, out var r) || r.Serve != DrinkServe.Mixed || SpiritOptic.All.Count == 0) return false;
            var m = r.MixSpec;
            return m.Spirit == SpiritKind.None || ShotsOf(m.Spirit) >= m.Shots;
        }

        public static int ShotsOf(SpiritKind kind) => Economy.PubLedger.Instance != null ? Economy.PubLedger.Instance.ShotsOf(kind) : 0;

        // ---------------------------------------------------------------- what's pouring

        /// <summary>Does the pub have a tap pouring this drink (so customers will ask for it)?</summary>
        public static bool Pours(DrinkType drink)
        {
            if (drink == DrinkType.None) return false;
            if (IsBottled(drink)) return BarFridge.All.Count > 0 && BottlesOf(drink) > 0;
            if (IsMixed(drink)) return CanMix(drink);
            foreach (var tap in BeerTap.All)
                if (tap != null && tap.Drink == drink) return true;
            return false;
        }

        /// <summary>Every different drink on a tap right now.</summary>
        public static List<DrinkType> Poured(List<DrinkType> into = null)
        {
            into ??= new List<DrinkType>();
            into.Clear();
            foreach (var tap in BeerTap.All)
                if (tap != null && tap.Drink != DrinkType.None && !into.Contains(tap.Drink)) into.Add(tap.Drink);
            // Bottles in the fridge count too (if there's a fridge to get them from).
            if (BarFridge.All.Count > 0)
                foreach (var r in All)
                    if (r.Serve == DrinkServe.Bottle && !r.Retired && BottlesOf(r.Type) > 0 && !into.Contains(r.Type)) into.Add(r.Type);
            // Mixed drinks, if there's a spirits bar with the spirit in.
            if (SpiritOptic.All.Count > 0)
                foreach (var r in All)
                    if (r.Serve == DrinkServe.Mixed && !r.Retired && CanMix(r.Type) && !into.Contains(r.Type)) into.Add(r.Type);
            return into;
        }

        /// <summary>The drink on cellar line 1–3 (what's plugged in, or the last one that was).</summary>
        public static DrinkType OnLine(DrinkType line)
        {
            foreach (var s in KegSocket.All)
                if (s != null && s.Line == line) return s.Drink;
            return line;
        }

        public static string LineName(DrinkType line) => Loc.F("Line {0}", (int)line);

        // ---------------------------------------------------------------- names

        /// <summary>Tidy a name a player typed: printable, no rich-text tags, trimmed, not too long for the network.</summary>
        public static string Clean(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (char ch in name)
                if (!char.IsControl(ch) && ch != '<' && ch != '>') sb.Append(ch);
            string s = sb.ToString().Trim();
            if (s.Length > MaxNameLength) s = s.Substring(0, MaxNameLength).Trim();
            // FixedString32Bytes holds 29 bytes of UTF-8: trim further if accents push it over.
            while (System.Text.Encoding.UTF8.GetByteCount(s) > 29 && s.Length > 0) s = s.Substring(0, s.Length - 1);
            return s;
        }

        private static readonly string[] NameFirst = { "Landlord's", "Old", "Golden", "Red", "Black", "Pint Puller's", "Last Orders", "Lock-In", "Sunday", "Copper", "Hoppy", "Tipsy", "Brewer's", "Village", "Dray Horse", "Saloon", "Twisted", "Cellar" };
        private static readonly string[] NameSecond = { "Gold", "Best", "Revenge", "Pride", "Ruin", "Special", "Bitter", "Nectar", "Mild", "Stout", "Session", "Pale", "Reserve", "Tipple", "Thunder", "Folly", "Delight", "Lager" };

        /// <summary>A pump-clip-ish name to start from (the player can type their own).</summary>
        public static string RandomName(DrinkStyle style)
        {
            string second = style switch
            {
                DrinkStyle.Stout => new[] { "Stout", "Porter", "Black", "Midnight" }[UnityEngine.Random.Range(0, 4)],
                DrinkStyle.Cider => new[] { "Scrumpy", "Cider", "Orchard", "Press" }[UnityEngine.Random.Range(0, 4)],
                DrinkStyle.Ipa => new[] { "IPA", "Hop Bomb", "Pale", "Haze" }[UnityEngine.Random.Range(0, 4)],
                DrinkStyle.Lager => new[] { "Lager", "Gold", "Pils", "Export" }[UnityEngine.Random.Range(0, 4)],
                _ => NameSecond[UnityEngine.Random.Range(0, NameSecond.Length)],
            };
            return Clean($"{NameFirst[UnityEngine.Random.Range(0, NameFirst.Length)]} {second}");
        }
    }

    public static class Money
    {
        /// <summary>1234 → "£12.34"; negative values get a minus sign.</summary>
        public static string Format(int pence)
        {
            string sign = pence < 0 ? "-" : "";
            pence = Mathf.Abs(pence);
            return $"{sign}£{pence / 100}.{pence % 100:00}";
        }
    }
}
