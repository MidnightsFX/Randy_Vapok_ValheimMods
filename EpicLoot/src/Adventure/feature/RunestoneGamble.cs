using EpicLoot.Crafting;
using EpicLoot.GatedItemType;
using EpicLoot.MagicItemEffects;
using System;
using System.Collections.Generic;
using System.Linq;
using Random = System.Random;

namespace EpicLoot.Adventure.Feature
{
    public partial class GambleAdventureFeature
    {
        private const int RunestoneRotationStream = 2;

        private List<SecretStashItemInfo> GetRunestoneGambles()
        {
            var results = new List<SecretStashItemInfo>();
            var config = AdventureDataManager.Config.Gamble.Runestones;
            if (config == null)
            {
                return results;
            }

            var categories = config.Categories.Where(IsAvailable).ToList();
            var random = new Func<int, Random>(cycle =>
                GetRandomForInterval(cycle, RefreshInterval, RunestoneRotationStream));
            var rotation = GetRotation(categories.Count, Rarities.Count, config.CategoriesPerRarity,
                GetCurrentInterval(), random);

            foreach (var rarity in Rarities.All)
            {
                var prefabName = $"EtchedRunestone{rarity}";
                var prefab = ObjectDB.instance.GetItemPrefab(prefabName);
                if (prefab == null || !config.CostsByRarity.TryGetValue(rarity, out var cost) || cost == null)
                {
                    continue;
                }

                foreach (var category in rotation[(int)rarity].Select(x => categories[x]))
                {
                    var rune = LootRoller.CreateLootItemData(prefab);
                    var effects = GetRunestoneEffects(category, GetCategoryItems(category), rarity);
                    if (rune == null || effects.Count == 0)
                    {
                        continue;
                    }

                    results.Add(new SecretStashItemInfo(prefabName, rune, cost.Clone(), true)
                    {
                        GuaranteedRarity = true,
                        Rarity = rarity,
                        RunestoneCategory = category.Name,
                        RunestoneEffects = effects
                    });
                }
            }

            return results;
        }

        /// <summary>
        /// The category indices each rarity offers this interval. Every rarity walks the same shuffled order
        /// from a different starting point, so within one cycle it offers every category, and the rarities do
        /// not share a category in the same interval while there are enough to go around.
        /// </summary>
        private static List<List<int>> GetRotation(int categoryCount, int rarityCount, int perRarity, int interval,
            Func<int, Random> getRandomForCycle)
        {
            var count = Math.Min(perRarity, categoryCount);
            if (count <= 0)
            {
                return Enumerable.Range(0, rarityCount).Select(_ => new List<int>()).ToList();
            }

            var blockCount = (categoryCount + count - 1) / count;
            var random = getRandomForCycle(interval / blockCount);
            var order = Enumerable.Range(0, categoryCount).OrderBy(_ => random.Next()).ToList();
            var starts = Enumerable.Range(0, blockCount).OrderBy(_ => random.Next()).ToList();

            var rotation = Enumerable.Range(0, rarityCount)
                .Select(rarity => (starts[rarity % blockCount] + interval) % blockCount)
                .Select(block => order.Skip(block * count).Take(count).ToList())
                .ToList();

            // The order rarely divides evenly, which leaves its last block short.
            foreach (var picks in rotation.Where(x => x.Count < count))
            {
                var spare = order.Where(x => !picks.Contains(x))
                    .OrderBy(x => rotation.Any(other => other.Contains(x)))
                    .Take(count - picks.Count)
                    .ToList();
                picks.AddRange(spare);
            }

            return rotation;
        }

        private static bool IsAvailable(RunestoneGambleCategory category)
        {
            return category != null &&
                GetItemTypes(category).Any() &&
                (!(category.Effects?.Count > 0) ||
                    category.Effects.Any(x => MagicItemEffectDefinitions.TryGet(x, out _)));
        }

        private static IEnumerable<string> GetItemTypes(RunestoneGambleCategory category)
        {
            var known = GatedItemTypeHelper.ItemsByTypeAndBoss;
            return category.ItemTypes?.Count > 0 ? category.ItemTypes.Where(known.ContainsKey) : known.Keys;
        }

        private static List<ItemDrop.ItemData> GetCategoryItems(RunestoneGambleCategory category)
        {
            return GetItemTypes(category)
                .SelectMany(type => GatedItemTypeHelper.ItemsByTypeAndBoss[type].Values)
                .SelectMany(names => names)
                .Distinct()
                .Select(name => ObjectDB.instance.GetItemPrefab(name))
                .Where(prefab => prefab != null)
                .Select(LootRoller.CreateLootItemData)
                .Where(item => item != null &&
                    (category.Skill == null || item.m_shared.m_skillType == category.Skill))
                .ToList();
        }

        /// <summary>
        /// The category's effects that can roll on at least one of the items at this rarity. An effect that
        /// needs another one beside it (Recalling needs Throwable) counts as if the item had it.
        /// </summary>
        private static List<MagicItemEffectDefinition> GetRunestoneEffects(RunestoneGambleCategory category,
            List<ItemDrop.ItemData> items, ItemRarity rarity)
        {
            var effects = new List<MagicItemEffectDefinition>();
            var candidates = category.Effects?.Count > 0
                ? category.Effects.Distinct()
                : MagicItemEffectDefinitions.AllDefinitions.Keys;

            foreach (var type in candidates)
            {
                if (!MagicItemEffectDefinitions.TryGet(type, out var definition) ||
                    EnchantCostsHelper.EffectIsDeprecated(definition) || !ModifyWithLowHealth.MayRoll(type))
                {
                    continue;
                }

                var magicItem = new MagicItem { Rarity = rarity };
                foreach (var needed in definition.Requirements?.MustHaveEffectTypes ?? new List<string>())
                {
                    magicItem.Effects.Add(new MagicItemEffect(needed));
                }

                if (items.Any(item => definition.CheckRequirements(item, magicItem)))
                {
                    effects.Add(definition);
                }
            }

            return effects
                .Where(x => x.CanBeRunified && x.SelectionWeight > 0)
                .OrderBy(x => x.SelectionWeight)
                .ThenBy(x => x.Type, StringComparer.Ordinal)
                .ToList();
        }

        private static ItemDrop.ItemData GenerateRunestone(SecretStashItemInfo itemInfo)
        {
            var effect = LootRoller.RollEffects(itemInfo.RunestoneEffects, itemInfo.Rarity, 1).FirstOrDefault();
            if (effect == null)
            {
                return null;
            }

            var rune = MagicItemFactory.Create(new MagicItemRequest
            {
                Runestone = true,
                Rarity = (int)itemInfo.Rarity,
                Effects = new List<RequestedEffect>
                {
                    new RequestedEffect { EffectType = effect.EffectType, EffectValue = effect.EffectValue }
                }
            }, out var error);

            if (rune == null)
            {
                EpicLoot.LogWarning($"Could not create a gambled {itemInfo.Rarity} runestone: {error}");
            }

            return rune;
        }
    }
}
