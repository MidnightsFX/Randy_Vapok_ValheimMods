using EpicLoot.Config;
using EpicLoot.ShardStones;
using HarmonyLib;
using JetBrains.Annotations;
using System.Collections.Generic;
using System.Linq;

namespace EpicLoot.Crafting;

public static class TransferMagicalEffects
{
    private static bool IsDoCraft;
    private static ItemDrop.ItemData CraftedItem = null;
    private static readonly List<ItemDrop.ItemData> ConsumedMagicItems = new ();

    private static void TransferMagicToCraftedItem()
    {
        if (!IsDoCraft || !ELConfig.TransferMagicItemToCrafts.Value || CraftedItem == null || ConsumedMagicItems.Count == 0) return;

        // Never clobber a crafted item that already carries magic. Fresh crafts are never pre-enchanted,
        // so this only skips items that already have enchants — e.g. upgrading a magic item, whose data
        // MagicItemData carries over inside AddItem, before this postfix.
        if (CraftedItem.GetMagicItem() != null)
            return;

        // Gather the magic items from every consumed ingredient, strongest first so that when two
        // items share an effect type the higher-rarity item's effect wins the exclusivity check.
        var sources = ConsumedMagicItems
            .Select(x => x.GetMagicItem())
            .Where(m => m != null)
            .OrderByDescending(m => m.Rarity)
            .ToList();
        if (sources.Count == 0)
            return;

        // Rarity is the highest among the sources (affects value-range display and background color;
        // each effect keeps its own stored value).
        var newMagicItem = new MagicItem { Rarity = sources[0].Rarity };

        // Bake the valid rolled effects from every source. Socketed effects are handled below with the
        // sockets themselves, so they are not folded in here (no double-dipping).
        foreach (var source in sources)
        {
            foreach (var effect in source.Effects)
            {
                // An effect with no registered definition is not carried over.
                if (!MagicItemEffectDefinitions.TryGet(effect.EffectType, out var def))
                    continue;

                // Same legality check the socket/rune system uses: allowed on this item type/rarity and
                // not violating exclusivity with what has already been added. checklootroll:false lets
                // no-roll (e.g. legendary) effects through when the item type allows them.
                if (!def.Requirements.CheckRequirements(CraftedItem, newMagicItem, effect.EffectType, checklootroll: false))
                    continue;

                newMagicItem.Effects.Add(new MagicItemEffect(effect.EffectType, effect.EffectValue));
            }
        }

        // Transfer sockets from the consumed item with the most sockets, keeping its shards/runestones
        // in place but re-resolved for the crafted item's type.
        var socketSource = sources
            .OrderByDescending(m => m.SocketCount)
            .ThenByDescending(m => m.Rarity)
            .FirstOrDefault();
        if (socketSource != null && socketSource.SocketCount > 0 && GatedItemType.GatedItemTypeHelper.IsSocketable(CraftedItem))
        {
            newMagicItem.SocketCount = socketSource.SocketCount; // capacity, including any open slots
            foreach (var socket in socketSource.Sockets)
            {
                if (socket == null)
                    continue;

                var carried = new SocketedEffect(null, socket.SourcePrefab, socket.SourceRarity)
                {
                    ShardType = socket.ShardType
                };

                // Shard sockets are left effect-less here: a shard's effect depends on the host item
                // type AND on what else the crafted item ends up carrying (same-color stacking decay),
                // so every shard is resolved together once the set is complete, below.
                if (socket.ShardType == ShardType.None && socket.Effect != null)
                    carried.Effect = new MagicItemEffect(socket.Effect.EffectType, socket.Effect.EffectValue);

                newMagicItem.Sockets.Add(carried);
            }

            ShardSocketManager.RecomputeSocketValues(CraftedItem, newMagicItem);
            DropInvalidRuneEffects(CraftedItem, newMagicItem);
        }

        if (newMagicItem.Effects.Count == 0 && newMagicItem.SocketCount == 0)
            return; // nothing valid carried over; leave the crafted item mundane

        newMagicItem.DisplayName = MagicItemNames.GetNameForItem(CraftedItem, newMagicItem);
        API.WithChangeReason(API.ChangeReason.Transfer, () => CraftedItem.SaveMagicItem(newMagicItem));
    }

    // A runestone keeps its fixed effect only if it is valid on the crafted item. The other sockets count
    // toward its required effects (a Recall rune beside a Throwable rune), so dropping one rune can unmeet
    // another's requirement, and the pass repeats until nothing changes.
    private static void DropInvalidRuneEffects(ItemDrop.ItemData item, MagicItem magicItem)
    {
        bool dropped;
        do
        {
            dropped = false;
            for (var i = 0; i < magicItem.Sockets.Count; i++)
            {
                var socket = magicItem.Sockets[i];
                if (socket.ShardType != ShardType.None || socket.Effect == null)
                    continue;

                var otherEffects = new List<string>();
                for (var j = 0; j < magicItem.Sockets.Count; j++)
                {
                    if (j != i && magicItem.Sockets[j].Effect != null)
                        otherEffects.Add(magicItem.Sockets[j].Effect.EffectType);
                }

                if (MagicItemEffectDefinitions.TryGet(socket.Effect.EffectType, out var def) &&
                    def.Requirements.CheckRequirements(item, magicItem, out _, out _, socket.Effect.EffectType,
                        checklootroll: false, socketedEffectTypes: otherEffects))
                    continue;

                socket.Effect = null;
                dropped = true;
            }
        } while (dropped);
    }

    [HarmonyPatch(typeof(InventoryGui), nameof(InventoryGui.DoCrafting))]
    static class InventoryGuiDoCraftingPatch
    {
        [UsedImplicitly]
        static void Prefix()
        {
            IsDoCraft = true;
        }

        [UsedImplicitly]
        static void Postfix()
        {
            TransferMagicToCraftedItem();
        }

        // A finalizer, so a craft that throws cannot leave the flag set and have every later RemoveItem treated
        // as a crafting cost.
        [UsedImplicitly]
        static System.Exception Finalizer(System.Exception __exception)
        {
            IsDoCraft = false;
            CraftedItem = null;
            ConsumedMagicItems.Clear();
            return __exception;
        }
    }

    // DoCrafting adds the crafted item through the Vector2i overload; the bool overload merely delegates
    // to this one, so patching here is the single choke point that reliably captures the crafted item.
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.AddItem), new []{typeof(string), typeof(int), typeof(int),
        typeof(int), typeof(long), typeof(string), typeof(Vector2i), typeof(bool), typeof(bool), typeof(bool)})]
    static class InventoryAddItemPatch
    {
        [UsedImplicitly]
        static void Postfix(Inventory __instance, ref ItemDrop.ItemData __result)
        {
            if (!IsDoCraft) return;
            
            CraftedItem = __result;
        }
    }

    private sealed class RemovalState
    {
        public Player Wearer;
        public List<ItemDrop.ItemData> Order;
        public readonly List<(ItemDrop.ItemData Item, int Stack)> Watched = new();
    }

    // Vanilla pays a cost from the first matching items in list order, worn or not, and never unequips what it
    // took: a consumed weapon stays in the hand, still working, beside the crafted item that took its enchantments.
    // So for the length of the call the player's worn copies go to the back of the list, and a worn copy taken
    // anyway is unequipped, as vanilla does for the item being upgraded. What was consumed is read from the
    // inventory afterwards rather than predicted, so a mod that changes which stacks are taken is followed too.
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.RemoveItem), new[] { typeof(string), typeof(int), typeof(int), typeof(bool) })]
    static class InventoryRemoveItemPatch
    {
        [UsedImplicitly]
        static void Prefix(Inventory __instance, string name, out RemovalState __state)
        {
            __state = null;
            if (!IsDoCraft || __instance == null) return;

            __state = new RemovalState();
            var list = __instance.m_inventory;
            var player = Player.m_localPlayer;
            if (player != null && player.GetInventory() == __instance)
            {
                __state.Wearer = player;
                if (list.Any(item => item.m_shared.m_name == name && IsWorn(player, item)))
                {
                    __state.Order = new List<ItemDrop.ItemData>(list);
                    list.Clear();
                    list.AddRange(__state.Order.Where(item => !IsWorn(player, item)));
                    list.AddRange(__state.Order.Where(item => IsWorn(player, item)));
                }
            }

            foreach (var item in list)
            {
                if (item.IsMagic() || (__state.Wearer != null && IsWorn(__state.Wearer, item)))
                    __state.Watched.Add((item, item.m_stack));
            }
        }

        [UsedImplicitly]
        static void Postfix(Inventory __instance, RemovalState __state)
        {
            if (__state == null) return;

            var list = __instance.m_inventory;
            if (__state.Order != null)
            {
                var before = new HashSet<ItemDrop.ItemData>(__state.Order);
                var after = new HashSet<ItemDrop.ItemData>(list);
                var restored = __state.Order.Where(after.Contains).Concat(list.Where(item => !before.Contains(item))).ToList();
                list.Clear();
                list.AddRange(restored);
            }

            foreach (var (item, stack) in __state.Watched)
            {
                var gone = !list.Contains(item);
                if (!gone && item.m_stack >= stack)
                    continue;

                if (item.IsMagic() && !ConsumedMagicItems.Contains(item))
                    ConsumedMagicItems.Add(item);

                if (gone && __state.Wearer != null && IsWorn(__state.Wearer, item))
                    __state.Wearer.UnequipItem(item);
            }
        }

        // A weapon stowed on the back (HideHandItems) counts as worn, and stays drawn there until UnequipItem
        // clears it.
        private static bool IsWorn(Humanoid wearer, ItemDrop.ItemData item) =>
            wearer.IsItemEquiped(item) || item == wearer.m_hiddenLeftItem || item == wearer.m_hiddenRightItem;
    }
}
