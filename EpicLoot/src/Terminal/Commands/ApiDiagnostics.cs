using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EpicLoot.LegendarySystem;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EpicLoot;

/// <summary>
/// Exercises the public API (<see cref="API"/>) from in-game, so the endpoints other plugins depend on
/// can be smoke-tested without building a consumer plugin.
/// </summary>
public static partial class TerminalManager
{
    private static Action<ItemDrop.ItemData, string> _apiChangeLogger;
    private static Action<ItemDrop.ItemData> _apiLootLogger;

    // The owner id the tooltip subcommands use for the override and the test editor.
    private const string ApiDebugId = "epicloot.debug";

    private static readonly List<string> ApiSubcommands =
        ["version", "query", "providers", "events", "roll", "create", "table", "noloot", "tooltip", "tooltipoverride",
         "tooltipedit"];

    private static readonly List<string> ApiTableOptions =
        ["level=", "luck=", "rolls=", "bonus", "drop", "noitems", "noshards", "nounidentified", "nomaterials"];

    // magicapi noloot <prefab> filters, by prefab, so a second call removes the one the first added.
    private static readonly Dictionary<string, Func<Character, bool>> ApiNoLootFilters = new();

    private static List<string> GetApiDiagnosticsOptions(string[] args)
    {
        return args.Length switch
        {
            2 => ApiSubcommands,
            3 when args[1] == "table" || args[1] == "noloot" => LootRoller.LootTables.Keys.OrderBy(x => x).ToList(),
            >= 4 when args[1] == "table" => ApiTableOptions,
            3 when args[1] == "tooltipoverride" || args[1] == "tooltipedit" => ["on", "off"],
            3 when args[1] == "create" => ["rune", .. GetValidMagicItemNames()],
            4 when args[1] == "create" => Enumerable.Range(0, Rarities.Count).Select(x => x.ToString()).ToList(),
            >= 5 when args[1] == "create" =>
            [
                .. MagicItemEffectDefinitions.AllDefinitions.Keys,
                .. UniqueLegendaryHelper.AllSets.Keys.Select(x => "set=" + x),
                .. UniqueLegendaryHelper.AllUniques.Keys.Select(x => "unique=" + x)
            ],
            _ => []
        };
    }

    private static void ApiDiagnostics(Terminal.ConsoleEventArgs args)
    {
        string subcommand = args.Length >= 2 ? args[1].ToLowerInvariant() : "help";

        switch (subcommand)
        {
            case "version":
                ApiPrintVersion();
                break;
            case "query":
                ApiPrintQuery();
                break;
            case "providers":
                ApiPrintProviders();
                break;
            case "events":
                ApiToggleEventLogging();
                break;
            case "roll":
                ApiRollOnHeldItem(args);
                break;
            case "create":
                ApiCreateItem(args);
                break;
            case "table":
                ApiRollLootTable(args);
                break;
            case "noloot":
                ApiToggleCreatureLoot(args);
                break;
            case "tooltip":
                ApiPrintTooltipData(args);
                break;
            case "tooltipoverride":
                ApiSetTooltipOverride(args);
                break;
            case "tooltipedit":
                ApiToggleTooltipEditor(args);
                break;
            default:
                Console.instance.Print("> magicapi version   - api version, plugin version, endpoint count");
                Console.instance.Print("> magicapi query     - run every read-only endpoint against the held item");
                Console.instance.Print("> magicapi providers - list registered inventory/equipment/sacrifice providers");
                Console.instance.Print("> magicapi events    - toggle a logging listener for change and loot events");
                Console.instance.Print("> magicapi roll <rarity> - TryMakeMagicItem on the held item");
                Console.instance.Print("> magicapi create <prefab|rune> <rarity> [Effect[=value] ...] [set=<SetID>] [unique=<LegendaryID>] - CreateMagicItem into your inventory");
                Console.instance.Print("> magicapi table <table> [level=N] [luck=F] [rolls=N] [bonus] [drop] [noitems] [noshards] [nounidentified] [nomaterials] - RollLootTable (or DropLootTable), results to the log");
                Console.instance.Print("> magicapi noloot [prefab] - toggle Epic Loot drops for the nearest creature, or a filter for a prefab");
                Console.instance.Print("> magicapi tooltip [details] - write the held item's tooltip data, and its text without Epic Loot, to the log");
                Console.instance.Print("> magicapi tooltipoverride on|off - claim the item tooltip as a test plugin");
                Console.instance.Print("> magicapi tooltipedit on|off - a test tooltip editor (adds a line, drops the first effect)");
                break;
        }
    }

    private static void ApiPrintVersion()
    {
        Console.instance.Print($"> API version: {API.GetApiVersion()}");
        Console.instance.Print($"> Plugin version: {API.GetPluginVersion()} ({API.GetPluginId()})");
        Console.instance.Print($"> Endpoints: {API.GetEndpointNames().Count}");
        Console.instance.Print($"> Rarities: {API.GetRarityCount()}");

        for (int i = 0; i < API.GetRarityCount(); i++)
        {
            Console.instance.Print($">   [{i}] {API.GetRarityDisplayNameByIndex(i)} {API.GetRarityColorByIndex(i)}");
        }
    }

    /// <returns>The item the player is holding, or null (with a console message) if there is none.</returns>
    private static ItemDrop.ItemData ApiGetHeldItem()
    {
        ItemDrop.ItemData item = Player.m_localPlayer?.GetInventory()?.GetEquippedItems()?.FirstOrDefault();
        if (item == null)
        {
            Console.instance.Print("> Equip an item first.");
        }

        return item;
    }

    private static void ApiPrintQuery()
    {
        ItemDrop.ItemData item = ApiGetHeldItem();
        if (item == null)
        {
            return;
        }

        Console.instance.Print($"> {item.m_shared.m_name}");
        Console.instance.Print($">   IsMagicItem            {API.IsMagicItem(item)}");

        // Deliberately probing the non-throwing wrapper: the underlying GetRarity throws for a plain item.
        int rarity = -1;
        bool hasRarity = API.TryGetRarity(item, ref rarity);
        Console.instance.Print($">   TryGetRarity           {hasRarity} ({(hasRarity ? rarity.ToString() : "n/a")})");

        Console.instance.Print($">   GetItemRarityColor     {API.GetItemRarityColor(item)}");
        Console.instance.Print($">   IsEpicLootItem         {API.IsEpicLootItem(item)}");
        Console.instance.Print($">   IsShardStone           {API.IsShardStone(item)}");
        Console.instance.Print($">   IsRunestone            {API.IsRunestone(item)}");
        Console.instance.Print($">   IsMagicCraftingMaterial{API.IsMagicCraftingMaterial(item)}");
        Console.instance.Print($">   IsUnidentified         {API.IsUnidentified(item)}");
        Console.instance.Print($">   CanBeMagicItem         {API.CanBeMagicItem(item)}");
        Console.instance.Print($">   Effect types known     {API.GetAllMagicEffectTypes().Count}");
        Console.instance.Print($">   EnchantCosts(Magic)    {API.GetEnchantCostsJson(item, 0)}");
        Console.instance.Print($">   SacrificeProducts      {API.GetSacrificeProductsJson(item)}");
        Console.instance.Print($">   MagicItemJson          {API.GetMagicItemJson(item) ?? "<none>"}");
    }

    private static void ApiPrintProviders()
    {
        Dictionary<string, List<string>> providers = API.GetRegisteredProviders();
        foreach (KeyValuePair<string, List<string>> family in providers)
        {
            string ids = family.Value.Count == 0 ? "<none>" : string.Join(", ", family.Value);
            Console.instance.Print($"> {family.Key}: {ids}");
        }
    }

    private static void ApiToggleEventLogging()
    {
        if (_apiChangeLogger != null)
        {
            API.RemoveMagicItemChangedListener(_apiChangeLogger);
            API.RemoveLootGeneratedListener(_apiLootLogger);
            _apiChangeLogger = null;
            _apiLootLogger = null;
            Console.instance.Print("> API event logging OFF");
            return;
        }

        _apiChangeLogger = (item, reason) =>
            EpicLoot.LogForce($"[magicapi] MagicItemChanged: {item?.m_shared?.m_name} reason={reason}");
        _apiLootLogger = item =>
            EpicLoot.LogForce($"[magicapi] LootGenerated: {item?.m_shared?.m_name}");

        API.AddMagicItemChangedListener(_apiChangeLogger);
        API.AddLootGeneratedListener(_apiLootLogger);
        Console.instance.Print("> API event logging ON (writes to the BepInEx log)");
    }

    private static void ApiPrintTooltipData(Terminal.ConsoleEventArgs args)
    {
        ItemDrop.ItemData item = ApiGetHeldItem();
        if (item == null)
        {
            return;
        }

        bool details = args.Length >= 3 && args[2].Equals("details", StringComparison.OrdinalIgnoreCase);
        string json = API.GetItemTooltipData(item, 0, details, true);
        EpicLoot.LogForce($"[magicapi] GetItemTooltipData({item.m_shared.m_name}): {json}");
        EpicLoot.LogForce($"[magicapi] GetItemTooltipWithoutEpicLoot({item.m_shared.m_name}): " +
            API.GetItemTooltipWithoutEpicLoot(item, 0, false, -1f, -1));
        Console.instance.Print($"> {item.m_shared.m_name}: tooltip data and the text without Epic Loot written to the BepInEx log");
    }

    private static void ApiSetTooltipOverride(Terminal.ConsoleEventArgs args)
    {
        bool on = args.Length < 3 || !args[2].Equals("off", StringComparison.OrdinalIgnoreCase);
        API.SetTooltipOverride(ApiDebugId, on);
        Console.instance.Print($"> Tooltip override as '{ApiDebugId}': {(on ? "ON" : "OFF")} (overridden: {API.IsTooltipOverridden()})");
    }

    private static void ApiToggleTooltipEditor(Terminal.ConsoleEventArgs args)
    {
        bool on = args.Length < 3 || !args[2].Equals("off", StringComparison.OrdinalIgnoreCase);
        if (!on)
        {
            Console.instance.Print($"> Test tooltip editor removed: {API.RemoveTooltipEditor(ApiDebugId)}");
            return;
        }

        bool added = API.AddTooltipEditor(ApiDebugId, (_, json) =>
        {
            JObject data = JObject.Parse(json);
            (data["Effects"] as JArray)?.FirstOrDefault()?.Remove();
            JArray extra = data["Extra"] as JArray ?? new JArray();
            extra.Add(new JObject { ["Anchor"] = "End", ["Text"] = "<color=#7fff7f>magicapi tooltip editor</color>" });
            data["Extra"] = extra;
            return data.ToString();
        });
        Console.instance.Print($"> Test tooltip editor added: {added}");
    }

    private static void ApiRollOnHeldItem(Terminal.ConsoleEventArgs args)
    {
        ItemDrop.ItemData item = ApiGetHeldItem();
        if (item == null)
        {
            return;
        }

        int rarity = args.Length >= 3 && int.TryParse(args[2], out int parsed) ? parsed : 0;
        bool result = API.TryMakeMagicItem(item, rarity, 0f, null);
        Console.instance.Print($"> TryMakeMagicItem({item.m_shared.m_name}, rarity {rarity}) = {result}");

        if (result)
        {
            Console.instance.Print($"> {API.GetMagicItemJson(item)}");
        }
    }

    // magicapi create <prefab|rune> <rarity> [Effect[=value] ...] [set=<SetID>] [unique=<LegendaryID>]: sends
    // the request through the JSON endpoint, the way a consumer would. An effect without "=value" is rolled.
    private static void ApiCreateItem(Terminal.ConsoleEventArgs args)
    {
        if (args.Length < 4)
        {
            Console.instance.Print("> Usage: magicapi create <prefab|rune> <rarity> [Effect[=value] ...] [set=<SetID>] [unique=<LegendaryID>]");
            return;
        }

        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Console.instance.Print("> Enter a world with a player first.");
            return;
        }

        bool rune = args[2].Equals("rune", StringComparison.OrdinalIgnoreCase);
        MagicItemRequest request = new MagicItemRequest
        {
            Prefab = rune ? null : args[2],
            Runestone = rune,
            // An unparsable rarity is passed on as -1, so the endpoint's own error is what shows.
            Rarity = int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int rarity) ? rarity : -1,
            Effects = new List<RequestedEffect>()
        };

        for (int index = 4; index < args.Length; index++)
        {
            string[] parts = args[index].Split(new[] { '=' }, 2);
            string value = parts.Length > 1 ? parts[1] : null;
            if (parts[0].Equals("set", StringComparison.OrdinalIgnoreCase))
            {
                request.SetID = value;
            }
            else if (parts[0].Equals("unique", StringComparison.OrdinalIgnoreCase))
            {
                request.LegendaryID = value;
            }
            else if (value == null)
            {
                request.Effects.Add(new RequestedEffect { EffectType = parts[0] });
            }
            else if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float effectValue))
            {
                request.Effects.Add(new RequestedEffect { EffectType = parts[0], EffectValue = effectValue });
            }
            else
            {
                Console.instance.Print($"> '{value}' is not a number. Use a period for decimals.");
                return;
            }
        }

        string json = JsonConvert.SerializeObject(request, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        string error = null;
        ItemDrop.ItemData item = API.CreateMagicItem(json, ref error);
        if (item == null)
        {
            Console.instance.Print($"> CreateMagicItem failed: {error}");
            return;
        }

        Console.instance.Print($"> Created {item.m_dropPrefab.name}: {API.GetMagicItemJson(item)}");
        if (!player.GetInventory().AddItem(item))
        {
            Vector3 position = player.transform.position + player.transform.forward * 2f + Vector3.up;
            ItemDrop.DropItem(item, item.m_stack, position, Quaternion.identity);
            Console.instance.Print("> Inventory full: dropped it at your feet.");
        }
    }

    // magicapi table <table> [level=N] [luck=F] [rolls=N] [bonus] [drop] [noitems] [noshards] [nounidentified]
    // [nomaterials]: rolls through the JSON endpoints, the way a consumer would, and writes each result to the log.
    private static void ApiRollLootTable(Terminal.ConsoleEventArgs args)
    {
        if (args.Length < 3)
        {
            Console.instance.Print("> Usage: magicapi table <table> [level=N] [luck=F] [rolls=N] [bonus] [drop] " +
                "[noitems] [noshards] [nounidentified] [nomaterials]");
            return;
        }

        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Console.instance.Print("> Enter a world with a player first.");
            return;
        }

        LootTableRequest request = new LootTableRequest { Table = args[2] };
        bool drop = false;
        for (int index = 3; index < args.Length; index++)
        {
            string[] parts = args[index].Split(new[] { '=' }, 2);
            string value = parts.Length > 1 ? parts[1] : null;
            switch (parts[0].ToLowerInvariant())
            {
                case "level" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int level):
                    request.Level = level;
                    break;
                case "rolls" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rolls):
                    request.Rolls = rolls;
                    break;
                case "luck" when float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float luck):
                    request.Luck = luck;
                    break;
                case "bonus":
                    request.BonusRolls = true;
                    break;
                case "drop":
                    drop = true;
                    break;
                case "noitems":
                    request.NoItems = true;
                    break;
                case "noshards":
                    request.NoShards = true;
                    break;
                case "nounidentified":
                    request.NoUnidentified = true;
                    break;
                case "nomaterials":
                    request.NoMaterials = true;
                    break;
                default:
                    Console.instance.Print($"> Unknown option '{args[index]}'. Numbers use a period for decimals.");
                    return;
            }
        }

        string json = JsonConvert.SerializeObject(request, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
        Vector3 position = player.transform.position + player.transform.forward * 2f + Vector3.up;
        string error = null;
        List<ItemDrop.ItemData> items = drop
            ? API.DropLootTable(json, position, ref error)?
                .Select(x => x != null && x.TryGetComponent(out ItemDrop itemDrop) ? itemDrop.m_itemData : null)
                .Where(x => x != null)
                .ToList()
            : API.RollLootTable(json, position, ref error);

        string endpoint = drop ? "DropLootTable" : "RollLootTable";
        if (items == null)
        {
            EpicLoot.LogForce($"[magicapi] {endpoint}({json}) refused: {error}");
            Console.instance.Print($"> {endpoint} refused: {error}");
            return;
        }

        EpicLoot.LogForce($"[magicapi] {endpoint}({json}): {items.Count} result(s)");
        Console.instance.Print($"> {endpoint}: {items.Count} result(s), listed in the BepInEx log");
        foreach (ItemDrop.ItemData item in items)
        {
            MagicItem magicItem = item.GetMagicItem();
            string magic = magicItem == null ? ""
                : magicItem.IsUnidentified ? $" {magicItem.Rarity} unidentified"
                : $" {magicItem.Rarity} [{string.Join(", ", magicItem.Effects.Select(x => x.EffectType))}]";
            EpicLoot.LogForce($"[magicapi]   {(item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name)} " +
                $"x{item.m_stack}{magic}");
        }
    }

    // magicapi noloot [prefab]: with no prefab, toggles the flag on the nearest creature within 10 m; with one, adds
    // or removes a filter that stops Epic Loot adding loot to that prefab.
    private static void ApiToggleCreatureLoot(Terminal.ConsoleEventArgs args)
    {
        if (args.Length >= 3)
        {
            string prefab = args[2];
            if (ApiNoLootFilters.TryGetValue(prefab, out Func<Character, bool> existing))
            {
                API.RemoveCreatureLootFilter(existing);
                ApiNoLootFilters.Remove(prefab);
                EpicLoot.LogForce($"[magicapi] Creature loot filter for {prefab} removed");
                Console.instance.Print($"> Filter removed: Epic Loot drops are back on for {prefab}.");
                return;
            }

            Func<Character, bool> filter = character => EpicLoot.GetCharacterCleanName(character) != prefab;
            API.AddCreatureLootFilter(filter);
            ApiNoLootFilters[prefab] = filter;
            EpicLoot.LogForce($"[magicapi] Creature loot filter for {prefab} added");
            Console.instance.Print($"> Filter added: Epic Loot adds no loot to {prefab}.");
            return;
        }

        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Console.instance.Print("> Enter a world with a player first.");
            return;
        }

        Character nearest = null;
        float nearestDistance = 10f;
        foreach (Character character in Character.GetAllCharacters())
        {
            if (character == null || character.IsPlayer())
            {
                continue;
            }

            float distance = Vector3.Distance(character.transform.position, player.transform.position);
            if (distance <= nearestDistance)
            {
                nearest = character;
                nearestDistance = distance;
            }
        }

        if (nearest == null)
        {
            Console.instance.Print("> No creature within 10 m.");
            return;
        }

        bool enabled = !API.IsCreatureLootEnabled(nearest);
        bool written = API.SetCreatureLootEnabled(nearest, enabled);
        string name = EpicLoot.GetCharacterCleanName(nearest);
        EpicLoot.LogForce($"[magicapi] SetCreatureLootEnabled({name}, {enabled}) = {written}");
        Console.instance.Print(written
            ? $"> Epic Loot drops {(enabled ? "on" : "off")} for {name}."
            : $"> Could not change {name}: see the BepInEx log.");
    }
}
