using System;
using System.Collections;
using System.IO;
using System.Linq;
using BarOwner.Bar;
using BarOwner.Customers;
using BarOwner.Building;
using BarOwner.Day;
using BarOwner.Decor;
using BarOwner.Economy;
using BarOwner.Events;
using BarOwner.Staff;
using Unity.Netcode;
using UnityEngine;
using BarOwner.Localization;

namespace BarOwner.Saving
{
    /// <summary>
    /// Save slots, owned by the host. The host picks a slot in the main menu (<see cref="CurrentSlot"/>);
    /// the game saves automatically at the end of every day (when the pub is empty and closed, so
    /// there's no half-finished state to capture) and loads when the host starts. Time played and
    /// "last played" are also updated when the host leaves. Clients don't touch files.
    /// Files: %USERPROFILE%/AppData/LocalLow/&lt;company&gt;/&lt;product&gt;/save_slot1..3.json
    /// </summary>
    public class SaveSystem : NetworkBehaviour
    {
        public static SaveSystem Instance { get; private set; }

        public const int SlotCount = 3;
        private const int Version = 3; // 3: the first-week unlocks and tutorial (older pubs have everything)

        /// <summary>The slot the host is playing (0-based). Set by the main menu before hosting.</summary>
        public static int CurrentSlot { get; set; }

        public static string SlotPath(int slot) => Path.Combine(Application.persistentDataPath, $"save_slot{slot + 1}.json");

        /// <summary>
        /// The game was called BarOwner until Nov 2026 and the company was DefaultCompany until 30 Nov 2026, and the save
        /// folder is named after both (…/LocalLow/&lt;company&gt;/&lt;game&gt;), so bring old pubs across the first time
        /// (copied, never moved: the old folders are left as they were; a slot that's already here is never overwritten).
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void BringOldSavesAcross()
        {
            try
            {
                string dir = Application.persistentDataPath;
                var parent = Directory.GetParent(dir);
                if (parent == null) return;
                var grand = parent.Parent;
                var candidates = new System.Collections.Generic.List<string> { Path.Combine(parent.FullName, "BarOwner") };
                if (grand != null)
                {
                    candidates.Add(Path.Combine(grand.FullName, "DefaultCompany", Application.productName));
                    candidates.Add(Path.Combine(grand.FullName, "DefaultCompany", "BarOwner"));
                }
                foreach (string old in candidates)
                {
                    if (string.Equals(Path.GetFullPath(old), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) || !Directory.Exists(old)) continue;
                    Directory.CreateDirectory(dir);
                    foreach (var file in Directory.GetFiles(old, "save_slot*.json"))
                    {
                        string target = Path.Combine(dir, Path.GetFileName(file));
                        if (!File.Exists(target)) File.Copy(file, target);
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning($"[SaveSystem] Couldn't bring old saves across: {e.Message}"); }
        }
        public static string SavePath => SlotPath(CurrentSlot);
        public static bool SlotExists(int slot) => File.Exists(SlotPath(slot));

        private float _sessionStart;
        private double _playSecondsBefore;
        private string _name = "My pub";
        private string _created;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            _sessionStart = Time.unscaledTime;
            // Wait a frame so every in-scene NetworkObject has spawned and set its defaults first.
            if (IsServer && SlotExists(CurrentSlot)) StartCoroutine(LoadNextFrame());
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit()
        {
            if (IsServer && IsSpawned) ServerSaveNow();
        }

        private double PlaySecondsNow => _playSecondsBefore + (Time.unscaledTime - _sessionStart);

        // ---------------------------------------------------------------- slots (main menu)

        /// <summary>What the main menu shows for a slot.</summary>
        public struct SlotInfo
        {
            public bool Exists, Readable, Fresh;
            public string Name;
            public int Day, TillPence;
            public float Reputation;
            public int Tier; // pub goals tier (0-5)
            public double PlaySeconds;
            public DateTime? LastPlayed;
        }

        public static SlotInfo PeekSlot(int slot)
        {
            var info = new SlotInfo { Name = $"Pub {slot + 1}" };
            if (!SlotExists(slot)) return info;
            info.Exists = true;
            try
            {
                var data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SlotPath(slot)));
                info.Readable = true;
                info.Fresh = data.fresh;
                if (!string.IsNullOrWhiteSpace(data.name)) info.Name = data.name;
                info.Day = Math.Max(1, data.day);
                info.TillPence = data.tillPence;
                info.Reputation = data.reputation;
                info.Tier = PubGoals.CurrentTier(data.record);
                info.PlaySeconds = data.playSeconds;
                if (DateTime.TryParse(data.lastPlayed, null, System.Globalization.DateTimeStyles.RoundtripKind, out var when)) info.LastPlayed = when;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SaveSystem] Couldn't read slot {slot + 1}: {e.Message}");
            }
            return info;
        }

        /// <summary>Start a brand-new pub in this slot (overwrites anything there).</summary>
        public static void CreateSlot(int slot, string name, bool skipTutorial = false, bool emptyPub = false)
        {
            var data = new SaveData
            {
                version = Version, fresh = true, day = 1, name = CleanName(name, slot), unlockAll = skipTutorial, emptyPub = emptyPub,
                created = DateTime.Now.ToString("o"), lastPlayed = DateTime.Now.ToString("o"),
            };
            File.WriteAllText(SlotPath(slot), JsonUtility.ToJson(data, true));
        }

        public static void RenameSlot(int slot, string name)
        {
            if (!SlotExists(slot)) return;
            try
            {
                var data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SlotPath(slot)));
                data.name = CleanName(name, slot);
                File.WriteAllText(SlotPath(slot), JsonUtility.ToJson(data, true));
            }
            catch (Exception e) { Debug.LogWarning($"[SaveSystem] Rename failed: {e.Message}"); }
        }

        public static void DeleteSlot(int slot)
        {
            if (SlotExists(slot)) File.Delete(SlotPath(slot));
        }

        private static string CleanName(string name, int slot)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) name = $"Pub {slot + 1}";
            return name.Length > 28 ? name.Substring(0, 28) : name;
        }

        /// <summary>SERVER: just update time played / last played in the file (when the host leaves mid-day).</summary>
        public void ServerRecordPlaytime()
        {
            if (!IsServer || !SlotExists(CurrentSlot)) return;
            try
            {
                var data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SavePath));
                data.playSeconds = PlaySecondsNow;
                data.lastPlayed = DateTime.Now.ToString("o");
                File.WriteAllText(SavePath, JsonUtility.ToJson(data, true));
                _playSecondsBefore = data.playSeconds;
                _sessionStart = Time.unscaledTime;
            }
            catch (Exception e) { Debug.LogWarning($"[SaveSystem] Couldn't record play time: {e.Message}"); }
        }

        // ---------------------------------------------------------------- save

        public void ServerSave()
        {
            if (!IsServer) return;
            Write(Capture());
        }

        /// <summary>The pub as it was when the doors opened today (what a mid-shift save writes).</summary>
        private SaveData _openingSnapshot;

        /// <summary>SERVER: remember the pub as it is right now, just before opening (DayClock calls this).</summary>
        public void ServerSnapshotOpening()
        {
            if (IsServer) _openingSnapshot = Capture();
        }

        /// <summary>
        /// SERVER: save from the pause menu (and when the host leaves or quits). Between shifts that's the pub exactly
        /// as it is, building and all. During a shift it's the pub as it was when you opened this morning (you'd
        /// carry on from opening time), since a half-served pub can't be written down. Returns what to tell the host.
        /// </summary>
        public string ServerSaveNow()
        {
            if (!IsServer) return "";
            var clock = DayClock.Instance;
            bool between = clock == null || clock.Phase == PubPhase.Closed;
            if (between)
            {
                ServerSave();
                return Loc.T("Game saved.");
            }
            if (_openingSnapshot != null)
            {
                _openingSnapshot.playSeconds = PlaySecondsNow;
                _openingSnapshot.lastPlayed = DateTime.Now.ToString("o");
                Write(_openingSnapshot);
                return Loc.T("Saved as of this morning: today's shift isn't saved until it ends.");
            }
            ServerRecordPlaytime();
            return Loc.T("Today's shift isn't saved until it ends.");
        }

        private void Write(SaveData data)
        {
            try
            {
                File.WriteAllText(SavePath, JsonUtility.ToJson(data, true));
                Debug.Log($"[SaveSystem] Saved day {data.day} to {SavePath}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] Save failed: {e.Message}");
                DayClock.Instance?.ServerAnnounce(Loc.T("Couldn't save the game! (see Console)"), 4f);
            }
        }

        private SaveData Capture()
        {
            var ledger = PubLedger.Instance;
            var data = new SaveData
            {
                version = Version,
                name = _name,
                unlockAll = DayClock.Instance != null && DayClock.Instance.EverythingUnlocked,
                milestones = DayClock.Instance != null ? DayClock.Instance.MilestoneMask : 0,
                created = _created ?? DateTime.Now.ToString("o"),
                lastPlayed = DateTime.Now.ToString("o"),
                playSeconds = PlaySecondsNow,
                day = DayClock.Instance != null ? DayClock.Instance.Day : 1,
                tillPence = BarTill.Instance != null ? BarTill.Instance.Pence : 0,
                reputation = ledger != null ? ledger.Reputation : 1f,
                loanPence = ledger != null ? ledger.LoanPence : 0,
                nightsAtFloor = ledger != null ? ledger.NightsAtFloor : 0,
                record = ledger != null ? ledger.Record : default,
                priceLager = ledger != null ? ledger.PricePence(DrinkType.Lager) : Drinks.PricePence(DrinkType.Lager),
                priceBitter = ledger != null ? ledger.PricePence(DrinkType.Bitter) : Drinks.PricePence(DrinkType.Bitter),
                priceCider = ledger != null ? ledger.PricePence(DrinkType.Cider) : Drinks.PricePence(DrinkType.Cider),
                bottles = ledger != null ? ledger.BottleStocks().Select(b => new BottleSave { id = b.id, count = b.count }).ToArray() : null,
                sockets = KegSocket.All.Select(s => new SocketData { line = (int)s.Line, connected = s.IsConnected, pints = s.Pints, drink = (int)s.Drink }).ToArray(),
                drinks = (ledger != null ? ledger.DrinkList : Drinks.All).Select(r => new DrinkSave
                {
                    id = r.Id, name = r.Name.ToString(), style = (int)r.Style, serve = (int)r.Serve, abv = r.AbvTenths, price = r.PricePence, retired = r.Retired, mix = r.Mix,
                }).ToArray(),
                spiritShots = ledger != null ? ledger.ServerSpiritShots() : null,
                kegs = Keg.All.Where(k => k != null && k.IsSpawned)
                    .Select(k => new KegData { drink = (int)k.Drink, pints = k.Pints, position = k.transform.position, rotation = k.transform.rotation })
                    .ToArray(),
                staff = StaffManager.Instance != null
                    ? StaffManager.Instance.ServerGetHired().Select(h => new StaffSave
                    {
                        id = h.Id, name = h.Name.ToString(), speed = h.Speed, charm = h.Charm, honesty = h.Honesty,
                        wagePence = h.WagePence, rota = h.Rota, role = h.Role,
                        personality = h.Personality, prefOff = h.PrefOff, morale = h.Morale, weekShifts = h.WeekShifts, xp = h.Xp,
                        wantsPence = h.WantsPence, sickDays = h.SickDays, barPin = h.BarPin,
                    }).ToArray()
                    : Array.Empty<StaffSave>(),
                regulars = RegularsBook.Instance != null ? RegularsBook.Instance.Export() : Array.Empty<RegularsBook.Regular>(),
                glassesOwned = GlassSink.Instance != null ? GlassSink.Instance.Owned : 0,
                hasFurniture = BuildManager.Instance != null,
                layoutVersion = BuildManager.LayoutVersion,
                rooms = RoomPainter.Instance != null ? RoomPainter.Instance.ServerExport() : Array.Empty<RoomCell>(),
                roofPieces = RoomPainter.Instance != null ? RoomPainter.Instance.ServerExportRoofs() : Array.Empty<RoofPiece>(),
                furniture = BuildManager.Instance != null ? BuildManager.Instance.ServerExport() : Array.Empty<BuildManager.FurnitureSave>(),
                history = ledger != null ? ledger.ServerGetHistory() : Array.Empty<DaySummary>(),
                reviews = ledger != null ? ledger.ServerGetReviews().Select(r => new ReviewSave { name = r.Name.ToString(), stars = r.Stars, text = r.Text.ToString(), day = r.Day }).ToArray() : Array.Empty<ReviewSave>(),
                expansions = ExpansionManager.Instance != null ? ExpansionManager.Instance.UnlockedMask : 0,
                eventSchedule = EventSchedule.Instance != null ? EventSchedule.Instance.PackedSchedule : 0,
                decor = DecorItem.All.Where(d => d != null && d.IsSpawned)
                    .Select(d => new DecorSave { type = (int)d.Type, position = d.transform.position, rotation = d.transform.rotation })
                    .ToArray(),
                pendingDeliveries = KegSupplier.Instance != null
                    ? KegSupplier.Instance.ServerPendingDrinks().Select(d => (int)d).ToArray()
                    : Array.Empty<int>(),
                foodStock = Kitchen.Kitchen.Instance != null ? Kitchen.Kitchen.Instance.ServerExportStock() : Array.Empty<int>(),
                foodPrices = Kitchen.Kitchen.Instance != null ? Kitchen.Kitchen.Instance.ServerExportPrices() : Array.Empty<int>(),
                foodDeliveries = Kitchen.Kitchen.Instance != null
                    ? Kitchen.Kitchen.Instance.ServerPendingDeliveries().Select(d => (int)d).ToArray()
                    : Array.Empty<int>(),
            };
            return data;
        }

        // ---------------------------------------------------------------- load

        private IEnumerator LoadNextFrame()
        {
            yield return null;

            SaveData data;
            try
            {
                data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SavePath));
            }
            catch (Exception e)
            {
                Debug.LogError($"[SaveSystem] Couldn't load save, starting fresh: {e.Message}");
                yield break;
            }

            _name = string.IsNullOrWhiteSpace(data.name) ? $"Pub {CurrentSlot + 1}" : data.name;
            _created = data.created;
            _playSecondsBefore = data.playSeconds;
            _sessionStart = Time.unscaledTime;
            // Pubs from before the first-week unlocks keep everything they had; the rest pick up where they were.
            DayClock.Instance?.ServerSetProgress(data.unlockAll || (!data.fresh && data.version < 3), data.milestones);
            if (data.fresh)
            {
                if (!data.emptyPub) BuildManager.Instance?.ServerPlaceStarterBar();
                // A brand-new pub: nothing to load yet (the first save happens at the end of day 1).
                // (A tutorial pub gets the guide's welcome instead.)
                if (data.unlockAll) DayClock.Instance?.ServerAnnounce(Loc.F("Welcome to {0}! Day 1", _name), 4f);
                yield break;
            }

            DayClock.Instance?.ServerSetDay(data.day);
            BarTill.Instance?.ServerSetBalance(data.tillPence);

            var ledger = PubLedger.Instance;
            if (ledger != null)
            {
                ledger.ServerSetReputation(data.reputation);
                ledger.ServerSetLoan(data.loanPence, data.nightsAtFloor);
                ledger.ServerSetRecord(data.record);
                // The pub's drinks (GDD M27). Pubs saved before custom drinks had the three, with just their prices.
                ledger.ServerClearBottles();
                if (data.bottles != null)
                    foreach (var b in data.bottles) ledger.ServerAddBottles((DrinkType)b.id, b.count);
                if (data.spiritShots != null)
                    for (int i = 1; i < data.spiritShots.Length && i <= Spirits.Kinds.Length; i++)
                        ledger.ServerAddShots((SpiritKind)i, data.spiritShots[i] - ledger.ShotsOf((SpiritKind)i));
                if (data.drinks != null && data.drinks.Length > 0)
                    ledger.ServerSetDrinks(data.drinks.Select(d =>
                    {
                        var r = d.serve == (int)DrinkServe.Mixed
                            ? Drinks.MakeMixed((byte)Mathf.Clamp(d.id, 1, 253), d.name, MixSpec.Unpack((ushort)d.mix), d.price)
                            : Drinks.Make((byte)Mathf.Clamp(d.id, 1, 253), d.name, (DrinkStyle)Mathf.Clamp(d.style, 0, Drinks.Styles.Length - 1), d.abv, d.price);
                        r.Serve = (DrinkServe)d.serve;
                        r.Retired = d.retired;
                        return r;
                    }));
                else
                {
                    ledger.ServerSetDrinks(Drinks.LineIds.Select(Drinks.Default));
                    if (data.priceLager > 0) ledger.ServerSetPrice(DrinkType.Lager, data.priceLager);
                    if (data.priceBitter > 0) ledger.ServerSetPrice(DrinkType.Bitter, data.priceBitter);
                    if (data.priceCider > 0) ledger.ServerSetPrice(DrinkType.Cider, data.priceCider);
                }
            }

            foreach (var saved in data.sockets ?? Array.Empty<SocketData>())
            {
                var socket = KegSocket.All.FirstOrDefault(s => (int)s.Line == saved.line);
                if (socket != null) socket.ServerSetState(saved.connected, saved.pints, (DrinkType)(saved.drink > 0 ? saved.drink : saved.line));
            }

            // Replace the scene's starting kegs with the saved ones.
            foreach (var keg in Keg.All.ToArray())
                if (keg != null && keg.IsSpawned) keg.NetworkObject.Despawn();

            var supplier = KegSupplier.Instance;
            if (supplier != null)
            {
                foreach (var k in data.kegs ?? Array.Empty<KegData>())
                    supplier.ServerSpawnKeg((DrinkType)k.drink, k.pints, k.position + Vector3.up * 0.05f, k.rotation);
                foreach (int drink in data.pendingDeliveries ?? Array.Empty<int>())
                    supplier.ServerQueueDelivery((DrinkType)drink, 5f);
            }

            if (StaffManager.Instance != null && data.staff != null)
                StaffManager.Instance.ServerSetHired(data.staff.Select(h => new StaffData
                {
                    Id = h.id, Name = new Unity.Collections.FixedString32Bytes(h.name), Speed = (byte)h.speed,
                    Charm = (byte)h.charm, Honesty = (byte)h.honesty, WagePence = h.wagePence, Rota = (byte)h.rota, Role = (byte)h.role,
                    Personality = (byte)h.personality, PrefOff = (byte)h.prefOff, WeekShifts = (byte)h.weekShifts, Xp = (ushort)h.xp,
                    WantsPence = h.wantsPence, SickDays = (byte)h.sickDays, BarPin = (byte)h.barPin,
                    Morale = (byte)(h.morale > 0 ? h.morale : 70), // saves from before morale existed
                }));

            ExpansionManager.Instance?.ServerSetUnlockedMask(data.expansions);
            RegularsBook.Instance?.Import(data.regulars);
            GlassSink.Instance?.ServerSetOwned(data.glassesOwned);
            if (data.hasFurniture) BuildManager.Instance?.ServerImport(data.furniture, data.layoutVersion); // older saves keep the default layout
            RoomPainter.Instance?.ServerImport(data.rooms);
            RoomPainter.Instance?.ServerImportRoofs(data.roofPieces);
            PubLedger.Instance?.ServerSetHistory(data.history);
            PubLedger.Instance?.ServerSetReviews((data.reviews ?? Array.Empty<ReviewSave>()).Select(r => new ReviewEntry
            {
                Name = new Unity.Collections.FixedString32Bytes(r.name ?? ""), Stars = (byte)Mathf.Clamp(r.stars, 1, 5),
                Text = new Unity.Collections.FixedString128Bytes(r.text ?? ""), Day = r.day,
            }));
            EventSchedule.Instance?.ServerSetPackedSchedule(data.eventSchedule);
            var kitchen = Kitchen.Kitchen.Instance;
            if (kitchen != null)
            {
                kitchen.ServerImport(data.foodStock, data.foodPrices);
                foreach (int d in data.foodDeliveries ?? Array.Empty<int>()) kitchen.ServerQueueDelivery((Kitchen.DishType)d, 5f);
            }
            if (DecorShop.Instance != null)
                foreach (var d in data.decor ?? Array.Empty<DecorSave>())
                    DecorShop.Instance.ServerSpawn((DecorType)d.type, d.position + Vector3.up * 0.05f, d.rotation);

            Debug.Log($"[SaveSystem] Loaded day {data.day}");
            DayClock.Instance?.ServerAnnounce(Loc.F("Welcome back to {0}! Day {1} · Till {2}", _name, data.day, Money.Format(data.tillPence)), 4f);
        }

        // ---------------------------------------------------------------- data

        [Serializable]
        private class SaveData
        {
            public int version;
            public bool unlockAll;      // tutorial skipped (or an older pub): everything open from day 1
            public int milestones;      // tutorial milestones reached (DayClock.Milestone bits)
            public int loanPence;       // owed on a brewery bail-out
            public int nightsAtFloor;   // nights in a row stuck at the overdraft limit
            public PubRecord record;    // lifetime numbers and pub goals done
            public string name;
            public bool fresh;          // just created: no pub state saved yet
            public bool emptyPub;       // started with no bar ("build it all yourself")
            public string created;      // ISO 8601
            public string lastPlayed;   // ISO 8601
            public double playSeconds;
            public int day;
            public int tillPence;
            public float reputation;
            public int priceLager, priceBitter, priceCider; // (before custom drinks; kept for older saves)
            public DrinkSave[] drinks;
            public BottleSave[] bottles;
            public int[] spiritShots;
            public SocketData[] sockets;
            public KegData[] kegs;
            public int[] pendingDeliveries;
            public StaffSave[] staff;
            public int eventSchedule;
            public int expansions;
            public RegularsBook.Regular[] regulars;
            public int glassesOwned;
            public bool hasFurniture;
            public int layoutVersion; // what the furniture list already knows about (older saves get new pieces added)
            public RoomCell[] rooms;
            public RoofPiece[] roofPieces;
            public BuildManager.FurnitureSave[] furniture;
            public DaySummary[] history;
            public ReviewSave[] reviews;
            public DecorSave[] decor;
            public int[] foodStock, foodPrices, foodDeliveries; // indexed by DishType (M15)
        }

        [Serializable]
        private class DecorSave
        {
            public int type;
            public Vector3 position;
            public Quaternion rotation;
        }

        [Serializable]
        private class ReviewSave
        {
            public string name;
            public int stars;
            public string text;
            public int day;
        }

        [Serializable]
        private class StaffSave
        {
            public int id;
            public string name;
            public int speed, charm, honesty, wagePence, rota, role;
            public int personality, prefOff, morale, weekShifts, xp;
            public int wantsPence, sickDays, barPin;
        }

        [Serializable]
        private class SocketData
        {
            public int line;
            public bool connected;
            public float pints;
            public int drink; // what's on the line (0 in older saves: the line's own drink)
        }

        [Serializable]
        private class BottleSave
        {
            public int id, count;
        }

        [Serializable]
        private class DrinkSave
        {
            public int id;
            public string name;
            public int style, serve, abv, price, mix;
            public bool retired;
        }

        [Serializable]
        private class KegData
        {
            public int drink;
            public float pints;
            public Vector3 position;
            public Quaternion rotation;
        }
    }
}
