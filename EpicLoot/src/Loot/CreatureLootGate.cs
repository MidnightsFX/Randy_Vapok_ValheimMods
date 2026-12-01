using System;
using System.Collections.Generic;
using UnityEngine;

namespace EpicLoot
{
    /// <summary>
    /// Whether Epic Loot adds anything to a dying creature's loot: its loot table roll and Prosperity's extra
    /// rolls, Lucky Loot, Riches, Headhunter, the boss per-player copies and the Fuling coin scale. Another mod
    /// turns that off for one creature with a flag on the creature's ZDO, or for any creature with a filter
    /// (API.SetCreatureLootEnabled, API.AddCreatureLootFilter). Every patch that adds to a creature's drops asks
    /// <see cref="IsCancelled(Character)"/> first.
    /// </summary>
    public static class CreatureLootGate
    {
        public const string ZdoNoLootKey = "el-noloot";

        private static readonly List<Func<Character, bool>> Filters = new List<Func<Character, bool>>();
        private static readonly HashSet<Func<Character, bool>> ReportedFilters = new HashSet<Func<Character, bool>>();

        // The GenerateDropList patches and then the roll all ask during one Character.OnDeath, so the first answer
        // is kept for that creature: a filter cannot cancel half of a death.
        private const float LatchLifetimeSeconds = 5f;
        private static Character _latchedCharacter;
        private static bool _latchedCancelled;
        private static float _latchedStamp;

        public static bool AddFilter(Func<Character, bool> filter)
        {
            if (filter == null || Filters.Contains(filter))
            {
                return false;
            }

            Filters.Add(filter);
            return true;
        }

        public static bool RemoveFilter(Func<Character, bool> filter)
        {
            ReportedFilters.Remove(filter);
            return filter != null && Filters.Remove(filter);
        }

        public static bool HasNoLootFlag(Character character)
        {
            ZDO zdo = character != null && character.m_nview != null ? character.m_nview.GetZDO() : null;
            return zdo != null && zdo.GetBool(ZdoNoLootKey);
        }

        public static bool IsCancelled(CharacterDrop characterDrop)
        {
            return characterDrop != null && IsCancelled(characterDrop.m_character);
        }

        public static bool IsCancelled(Character character)
        {
            if (character == null)
            {
                return false;
            }

            if (_latchedCharacter == character && Time.time - _latchedStamp <= LatchLifetimeSeconds)
            {
                return _latchedCancelled;
            }

            string cancelledBy = HasNoLootFlag(character) ? "flag" : AskFilters(character) ? null : "filter";
            _latchedCharacter = character;
            _latchedCancelled = cancelledBy != null;
            _latchedStamp = Time.time;

            if (_latchedCancelled)
            {
                EpicLoot.Log($"Epic Loot drops cancelled for {EpicLoot.GetCharacterCleanName(character)} by a {cancelledBy}.");
            }

            return _latchedCancelled;
        }

        // A filter that throws is reported once and counts as allowing the drops.
        private static bool AskFilters(Character character)
        {
            foreach (Func<Character, bool> filter in Filters.ToArray())
            {
                try
                {
                    if (!filter(character))
                    {
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    if (ReportedFilters.Add(filter))
                    {
                        EpicLoot.LogErrorForce($"[EpicLoot.API] Creature loot filter threw: {ex}");
                    }
                }
            }

            return true;
        }
    }
}
