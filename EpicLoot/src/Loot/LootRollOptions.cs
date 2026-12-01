using System;
using Newtonsoft.Json;

namespace EpicLoot
{
    // What a rolled drop comes out as, for blocking kinds in an API roll. A shardstone or enchanting material the
    // table names itself is its own kind, not an Item.
    [Flags]
    internal enum LootResultKind
    {
        None = 0,
        Items = 1,
        Shards = 2,
        Unidentified = 4,
        Materials = 8,
        All = Items | Shards | Unidentified | Materials
    }

    // A loot table roll asked for through the API. A kill passes none, and rolls as before.
    internal sealed class LootRollOptions
    {
        // Null reads the luck at the drop point, as a kill does.
        public float? Luck;
        public int Rolls = 1;
        public bool BonusRolls;
        public LootResultKind Blocked;

        public bool Allows(LootResultKind kind) => (Blocked & kind) == 0;
    }

// Fields only Newtonsoft fills in are never assigned as far as the compiler can see.
#pragma warning disable CS0649

    // What API.RollLootTable and API.DropLootTable are asked for, read from the caller's JSON. The shim's
    // LootTableRequest (EpicLootAPI/src/LootGen.cs) mirrors it field for field: add fields, never rename one.
    internal sealed class LootTableRequest
    {
        public string Table;
        public int Level = 1;
        public float? Luck;
        public int Rolls = 1;
        public bool BonusRolls;
        public bool NoItems;
        public bool NoShards;
        public bool NoUnidentified;
        public bool NoMaterials;

        [JsonIgnore]
        public LootResultKind Blocked =>
            (NoItems ? LootResultKind.Items : LootResultKind.None) |
            (NoShards ? LootResultKind.Shards : LootResultKind.None) |
            (NoUnidentified ? LootResultKind.Unidentified : LootResultKind.None) |
            (NoMaterials ? LootResultKind.Materials : LootResultKind.None);
    }

#pragma warning restore CS0649
}
