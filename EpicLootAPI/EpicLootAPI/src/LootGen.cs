using JetBrains.Annotations;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace EpicLootAPI;

/// <summary>
/// What to roll with <see cref="EpicLoot.RollLootTable(LootTableRequest, Vector3, out string)"/> and
/// <see cref="EpicLoot.DropLootTable(LootTableRequest, Vector3, out string)"/>. Mirrors Epic Loot's own request
/// (EpicLoot/src/Loot/LootRollOptions.cs) field for field.
/// </summary>
[Serializable]
[PublicAPI]
public class LootTableRequest
{
    /// <summary>A loot table as loottables.json names it: a creature prefab ("Troll"), a template
    /// ("Tier3Mob") or a chest ("TreasureMapChest_Meadows").</summary>
    public string Table = "";

    /// <summary>The creature level the roll is for: 1 has no stars, 2 is one star.</summary>
    public int Level = 1;

    /// <summary>A luck factor, as <see cref="EpicLoot.GetLuckFactor"/> returns; null uses the luck at the
    /// position, from the world setting and nearby players' Luck.</summary>
    public float? Luck;

    /// <summary>How many times to roll the table, from 1 to 50.</summary>
    public int Rolls = 1;

    /// <summary>Also roll Prosperity's extra rolls for players near the position, as a kill does.</summary>
    public bool BonusRolls;

    /// <summary>No gear or other items the table picks (runestones and Brokkr's Gift included).</summary>
    public bool NoItems;

    /// <summary>No shardstones, whether the table names one or a drop would turn into one.</summary>
    public bool NoShards;

    /// <summary>No unidentified items.</summary>
    public bool NoUnidentified;

    /// <summary>No enchanting materials, whether the table names them or a drop would turn into them.</summary>
    public bool NoMaterials;
}

/// <summary>
/// Generating magic items and extending loot tables. The supported replacement for compiling against a
/// publicized EpicLoot.dll and calling <c>LootRoller</c> directly.
/// </summary>
public static partial class EpicLoot
{
    private static readonly Method API_TryMakeMagicItem = new("TryMakeMagicItem");
    private static readonly Method API_RollMagicItemJson = new("RollMagicItemJson");
    private static readonly Method API_ApplyMagicItemJson = new("ApplyMagicItemJson");
    private static readonly Method API_GetLuckFactor = new("GetLuckFactor");
    private static readonly Method API_RollEffectCountForRarity = new("RollEffectCountForRarity");
    private static readonly Method API_GetLegendaryIDs = new("GetLegendaryIDs");
    private static readonly Method API_GetLegendaryInfoJson = new("GetLegendaryInfoJson");
    private static readonly Method API_GetAvailableEffectTypes = new("GetAvailableEffectTypes");
    private static readonly Method API_AddLootTables = new("AddLootTables");
    private static readonly Method API_UpdateLootTables = new("UpdateLootTables");
    private static readonly Method API_RollLootTable = new("RollLootTable");
    private static readonly Method API_DropLootTable = new("DropLootTable");
    private static readonly Method API_SetCreatureLootEnabled = new("SetCreatureLootEnabled");
    private static readonly Method API_IsCreatureLootEnabled = new("IsCreatureLootEnabled");
    private static readonly Method API_AddCreatureLootFilter = new("AddCreatureLootFilter", typeof(Func<Character, bool>));
    private static readonly Method API_RemoveCreatureLootFilter = new("RemoveCreatureLootFilter", typeof(Func<Character, bool>));

    /// <summary>
    /// Rolls a magic item of the given rarity and stamps it onto <paramref name="item"/>, reproducing
    /// the whole drop flow: effect selection, socket count, legendary assignment, randomized wear, and
    /// the display name.
    /// </summary>
    /// <param name="item">The item to enchant in place. Must satisfy <see cref="CanBeMagicItem"/>.</param>
    /// <param name="rarity">Target rarity</param>
    /// <param name="luck">Luck factor, from <see cref="GetLuckFactor"/>. 0 for none.</param>
    /// <param name="legendaryID">Optional legendary/mythic id to force. The roll fails rather than
    /// silently downgrading if the id is unknown or does not fit the item.</param>
    /// <returns>true if the item is now magic</returns>
    [PublicAPI]
    public static bool TryMakeMagicItem(this ItemDrop.ItemData item, ItemRarity rarity, float luck = 0f,
        string? legendaryID = null)
    {
        object[] result = API_TryMakeMagicItem.Invoke(item, (int)rarity, luck, legendaryID ?? "");
        bool output = (bool)(result[0] ?? false);
        logger.LogDebug($"Made magic item: {item?.m_shared?.m_name}, {rarity}, {output}");
        return output;
    }

    /// <summary>
    /// Rolls a magic item without applying it, so you can inspect or adjust it first. Apply it with
    /// <see cref="ApplyMagicItem"/>.
    /// </summary>
    /// <param name="rarity">Target rarity</param>
    /// <param name="item">The item the roll is for; effect selection depends on it</param>
    /// <param name="luck">Luck factor, 0 for none</param>
    /// <returns>The rolled magic item, or null if the roll was not possible</returns>
    [PublicAPI]
    public static MagicItem? RollMagicItem(ItemRarity rarity, ItemDrop.ItemData item, float luck = 0f)
    {
        string json = (string)(API_RollMagicItemJson.Invoke((int)rarity, item, luck)[0] ?? "");
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<MagicItem>(json);
        }
        catch
        {
            logger.LogWarning("Failed to parse rolled magic item");
            return null;
        }
    }

    /// <summary>Applies rolled or hand-authored magic data to an item.</summary>
    /// <returns>true if applied</returns>
    [PublicAPI]
    public static bool ApplyMagicItem(this ItemDrop.ItemData item, MagicItem magicItem)
    {
        if (magicItem == null)
        {
            return false;
        }

        string json = JsonConvert.SerializeObject(magicItem);
        return (bool)(API_ApplyMagicItemJson.Invoke(item, json)[0] ?? false);
    }

    /// <param name="position">World position the loot is dropping at</param>
    /// <returns>The luck factor in effect there, from the world luck setting and nearby players' Luck
    /// magic effects.</returns>
    [PublicAPI]
    public static float GetLuckFactor(Vector3 position)
    {
        return (float)(API_GetLuckFactor.Invoke(position)[0] ?? 0f);
    }

    /// <returns>How many effects a fresh roll of this rarity would get.</returns>
    [PublicAPI]
    public static int RollEffectCountForRarity(ItemRarity rarity)
    {
        return (int)(API_RollEffectCountForRarity.Invoke((int)rarity)[0] ?? 0);
    }

    /// <param name="rarity">Only Legendary and Mythic have entries</param>
    /// <returns>Every registered legendary/mythic id at that rarity, including ones other plugins added.</returns>
    [PublicAPI]
    public static List<string> GetLegendaryIDs(ItemRarity rarity)
    {
        return (List<string>)(API_GetLegendaryIDs.Invoke((int)rarity)[0] ?? new List<string>());
    }

    /// <param name="legendaryID">A legendary or mythic id</param>
    /// <returns>The legendary definition, or null if unknown</returns>
    [PublicAPI]
    public static LegendaryInfo? GetLegendaryInfo(string legendaryID)
    {
        string json = (string)(API_GetLegendaryInfoJson.Invoke(legendaryID)[0] ?? "");
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<LegendaryInfo>(json);
        }
        catch
        {
            logger.LogWarning($"Failed to parse legendary info for {legendaryID}");
            return null;
        }
    }

    /// <summary>
    /// The effect types that could legally be rolled onto this item, honoring rarity, item type, skill,
    /// exclusivity and any registered external requirement.
    /// </summary>
    /// <param name="item">The candidate item</param>
    /// <param name="rarity">Rarity to evaluate against when <paramref name="magicItem"/> is null</param>
    /// <param name="magicItem">The magic data the item would have; null for an empty roll</param>
    [PublicAPI]
    public static List<string> GetAvailableEffectTypes(this ItemDrop.ItemData item, ItemRarity rarity,
        MagicItem? magicItem = null)
    {
        string json = magicItem == null ? "" : JsonConvert.SerializeObject(magicItem);
        return (List<string>)(API_GetAvailableEffectTypes.Invoke(item, json, (int)rarity)[0]
                              ?? new List<string>());
    }

    /// <summary>
    /// Adds loot tables at runtime. Registrations are cached by Epic Loot and re-applied whenever
    /// loottables.json reloads or a dedicated server pushes its copy, so they survive both.
    /// </summary>
    /// <param name="json">JSON serialized loot table, or an array of them</param>
    /// <returns>true if added</returns>
    [PublicAPI]
    public static bool AddLootTables(string json)
    {
        object[] result = API_AddLootTables.Invoke(json);
        if (result[0] is not string key)
        {
            return false;
        }

        RunTimeRegistry.Register(json, key);
        logger.LogDebug("Registered external loot tables");
        return true;
    }

    /// <summary>
    /// Replaces previously added loot tables. Pass the exact same <paramref name="originalJson"/> string
    /// instance you handed to <see cref="AddLootTables"/>.
    /// </summary>
    /// <returns>true if updated</returns>
    [PublicAPI]
    public static bool UpdateLootTables(string originalJson, string json)
    {
        if (!RunTimeRegistry.TryGetValue(originalJson, out string key))
        {
            return false;
        }

        return (bool)(API_UpdateLootTables.Invoke(key, json)[0] ?? false);
    }

    /// <summary>
    /// Rolls one of Epic Loot's loot tables the way a kill would, gated by the local player's progress, and
    /// returns the loot without placing it anywhere. Add it with <c>Inventory.AddItem(item)</c>. Needs a local
    /// player, so a dedicated server asks the rewarded player's client to roll. Requires API 5.
    /// </summary>
    /// <param name="request">what to roll</param>
    /// <param name="position">where the loot drops: the luck there when the request has none, Prosperity, and
    /// the biome shardstones and unidentified items are drawn from</param>
    /// <param name="error">why nothing was rolled, or "" on success</param>
    /// <returns>The loot, empty when the roll gave nothing, or null when refused or Epic Loot is missing or
    /// older than API 5.</returns>
    [PublicAPI]
    public static List<ItemDrop.ItemData>? RollLootTable(LootTableRequest request, Vector3 position, out string error)
    {
        return InvokeLootTableRoll<ItemDrop.ItemData>(API_RollLootTable, "RollLootTable", request, position, out error);
    }

    /// <summary>
    /// Rolls a loot table as <see cref="RollLootTable"/> does and drops the loot at <paramref name="position"/>,
    /// scattered the way a kill's drops are. Requires API 5.
    /// </summary>
    /// <returns>The dropped objects, empty when the roll gave nothing, or null when refused.</returns>
    [PublicAPI]
    public static List<GameObject>? DropLootTable(LootTableRequest request, Vector3 position, out string error)
    {
        return InvokeLootTableRoll<GameObject>(API_DropLootTable, "DropLootTable", request, position, out error);
    }

    private static List<T>? InvokeLootTableRoll<T>(Method method, string name, LootTableRequest request,
        Vector3 position, out string error)
    {
        error = "";
        if (request == null)
        {
            error = "no request";
            return null;
        }

        string json = JsonConvert.SerializeObject(request, RequestJsonSettings);
        object[] result = method.Invoke(json, position, "");
        if (result[0] is List<T> loot)
        {
            return loot;
        }

        // Epic Loot fills in the reason; it stays empty only when the endpoint was never reached.
        error = result[3] as string ?? "";
        if (error.Length == 0)
        {
            error = $"Epic Loot is not loaded or has no {name} (API 5)";
        }

        return null;
    }

    /// <summary>
    /// Turns Epic Loot's drops off (or back on) for one creature: its loot table roll, Prosperity, Lucky Loot,
    /// Riches, Headhunter and the boss per-player copies. Stored on the creature, so it holds through saves and
    /// owner changes. Call it where the creature was spawned, since only its owner can write it. Requires API 5.
    /// </summary>
    /// <returns>true if written</returns>
    [PublicAPI]
    public static bool SetCreatureLootEnabled(this Character character, bool enabled)
    {
        return (bool)(API_SetCreatureLootEnabled.Invoke(character, enabled)[0] ?? false);
    }

    /// <returns>false when <see cref="SetCreatureLootEnabled"/> turned this creature's Epic Loot drops off</returns>
    [PublicAPI]
    public static bool IsCreatureLootEnabled(this Character character)
    {
        return (bool)(API_IsCreatureLootEnabled.Invoke(character)[0] ?? true);
    }

    /// <summary>
    /// Asked once each time a creature dies, on the machine that owns it, before Epic Loot rolls anything for it.
    /// Return false to stop Epic Loot adding loot to that creature. Register it on every machine, since the
    /// owner may be any of them. Requires API 5.
    /// </summary>
    /// <returns>true if added</returns>
    [PublicAPI]
    public static bool AddCreatureLootFilter(Func<Character, bool> filter)
    {
        return (bool)(API_AddCreatureLootFilter.Invoke(filter)[0] ?? false);
    }

    /// <returns>true if the filter was removed</returns>
    [PublicAPI]
    public static bool RemoveCreatureLootFilter(Func<Character, bool> filter)
    {
        return (bool)(API_RemoveCreatureLootFilter.Invoke(filter)[0] ?? false);
    }
}
