using JetBrains.Annotations;
using System;

namespace EpicLoot;

/// <summary>
/// Stopping Epic Loot adding loot to a creature: its loot table roll and Prosperity's extra rolls, Lucky Loot,
/// Riches, Headhunter, the boss per-player copies and the Fuling coin scale. The creature's vanilla drops are
/// left as vanilla and other mods make them. The decision is made once per death, on the creature's owner,
/// before anything is rolled.
/// </summary>
public static partial class API
{
    /// <summary>
    /// Turns Epic Loot's drops off (or back on) for one creature. Stored on the creature's ZDO, so it holds
    /// through saves, reloads and owner changes.
    /// </summary>
    /// <param name="character">The creature. This machine must own it, as it does right after spawning it.</param>
    /// <param name="enabled">false stops Epic Loot adding loot when it dies</param>
    /// <returns>true if written; false for a missing or invalid creature, or one this machine does not own</returns>
    [PublicAPI]
    public static bool SetCreatureLootEnabled(Character character, bool enabled)
    {
        ZNetView view = character != null ? character.m_nview : null;
        if (view == null || !view.IsValid())
        {
            OnError?.Invoke("SetCreatureLootEnabled needs a creature that is in the world.");
            return false;
        }

        if (!view.IsOwner())
        {
            OnError?.Invoke($"SetCreatureLootEnabled: this machine does not own {character.name}; " +
                "call it where the creature was spawned.");
            return false;
        }

        view.GetZDO().Set(CreatureLootGate.ZdoNoLootKey, !enabled);
        return true;
    }

    /// <returns>false when <see cref="SetCreatureLootEnabled"/> turned this creature's Epic Loot drops off.
    /// Filters are asked only when the creature dies, so they are not part of this answer.</returns>
    [PublicAPI]
    public static bool IsCreatureLootEnabled(Character character)
    {
        return !CreatureLootGate.HasNoLootFlag(character);
    }

    /// <summary>
    /// Asked once each time a creature dies, on the machine that owns it, before Epic Loot rolls anything for it.
    /// Register it on every machine (it runs wherever the creature's owner is). A filter that throws is logged once
    /// and counts as allowing the drops.
    /// </summary>
    /// <param name="filter">Receives the dying creature; return false to stop Epic Loot adding loot to it.</param>
    /// <returns>true if added; false for null or a filter already added</returns>
    [PublicAPI]
    public static bool AddCreatureLootFilter(Func<Character, bool> filter)
    {
        return CreatureLootGate.AddFilter(filter);
    }

    /// <returns>true if the filter was registered and is now removed</returns>
    [PublicAPI]
    public static bool RemoveCreatureLootFilter(Func<Character, bool> filter)
    {
        return CreatureLootGate.RemoveFilter(filter);
    }
}
