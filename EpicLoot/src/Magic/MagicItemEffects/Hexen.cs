using EpicLoot.General;
using EpicLoot.MagicItemEffects.Shards;
using EpicLoot.src.Magic.MagicItemEffects.Helpers;
using UnityEngine;

namespace EpicLoot
{
    public static partial class MagicEffectType
    {
        public static string Hexen = nameof(Hexen);
    }
}

namespace EpicLoot.MagicItemEffects
{
    // The form itself lives in Transformation.HexenForm, which polls this effect on the owner. The value is the Eitr
    // drained per second of flight.
    public static class Hexen
    {
        public const float DefaultScale = 0.6f;          // multiplier on the witch's native size
        public const float DefaultMinEitr = 10f;         // Eitr needed before the wearer can take off
        public const float DefaultWeaponDamage = 150f;   // weapon damage per cast that leaves her damage as it is: her blast's own
        public const float DefaultMinDamage = 50f;       // % of her damage the weakest weapons leave
        public const float DefaultMaxDamage = 300f;      // % of her damage the strongest weapons reach
        public const float DefaultAttackEitr = 15f;      // Eitr a blast or bolt costs at 100% damage
        public const float DefaultAttackStamina = 5f;    // stamina a blast or bolt costs

        // The Eitr cost follows the damage less steeply: about 75% of it at half damage, 155% at triple.
        private const float EitrCostExponent = 0.4f;

        private const string ScaleKey = "Scale";
        private const string MinEitrKey = "MinEitr";
        private const string WeaponDamageKey = "WeaponDamage";
        private const string MinDamageKey = "MinDamage";
        private const string MaxDamageKey = "MaxDamage";
        private const string AttackEitrKey = "AttackEitr";
        private const string AttackStaminaKey = "AttackStamina";

        public static float Scale => EffectConfig.GetClamped(MagicEffectType.Hexen, ScaleKey, DefaultScale, 0.2f, 1.5f);
        public static float MinEitr => EffectConfig.GetClamped(MagicEffectType.Hexen, MinEitrKey, DefaultMinEitr, 1f, 1000f);
        public static float WeaponDamage => EffectConfig.GetClamped(MagicEffectType.Hexen, WeaponDamageKey, DefaultWeaponDamage, 1f, 100000f);
        public static float MinDamage => EffectConfig.GetClamped(MagicEffectType.Hexen, MinDamageKey, DefaultMinDamage, 0f, 10000f);
        public static float MaxDamage => Mathf.Max(MinDamage, EffectConfig.GetClamped(MagicEffectType.Hexen, MaxDamageKey, DefaultMaxDamage, 0f, 10000f));
        public static float AttackEitr => EffectConfig.GetClamped(MagicEffectType.Hexen, AttackEitrKey, DefaultAttackEitr, 0f, 1000f);
        public static float AttackStamina => EffectConfig.GetClamped(MagicEffectType.Hexen, AttackStaminaKey, DefaultAttackStamina, 0f, 1000f);

        // The drain the hexen console command flies on without the set: the Legendary value.
        public static float FallbackDrain =>
            MagicItemEffectDefinitions.Get(MagicEffectType.Hexen)?.GetValuesForRarity(ItemRarity.Legendary)?.MinValue ?? 3f;

        public static void RegisterDisplayValues()
        {
            MagicItem.RegisterDisplayValues(MagicEffectType.Hexen,
                value => new object[] { value, MinEitr, MinDamage, MaxDamage, AttackEitr, AttackStamina });
            MagicItem.RegisterLiveReadout(MagicEffectType.Hexen, "$mod_epicloot_me_hexen_readout",
                _ => Player.m_localPlayer == null ? null : new object[] { DamageScale(Player.m_localPlayer) * 100f });
        }

        /// <summary>
        /// The share of her own damage the form's attacks deal: the held weapon's damage per cast against
        /// WeaponDamage, kept between MinDamage and MaxDamage. A staff's damage is per projectile, so a volley
        /// counts every projectile in it.
        /// </summary>
        public static float DamageScale(Player player)
        {
            var weapon = HeldWeapon(player);
            var perCast = 0f;
            if (weapon != null)
            {
                perCast = weapon.GetDamage().EpicLootGetTotalDamage();
                var attack = weapon.m_shared.m_attack;
                if (attack.m_attackType == Attack.AttackType.Projectile)
                {
                    perCast *= Mathf.Max(1, attack.m_projectiles);
                }
            }

            return Mathf.Clamp(perCast / WeaponDamage, MinDamage * 0.01f, MaxDamage * 0.01f);
        }

        public static float EitrCostScale(float damageScale)
        {
            return Mathf.Pow(damageScale, EitrCostExponent);
        }

        // Flight takes m_eitr directly rather than through UseEitr, so the reductions an attack's Eitr cost gets are
        // applied here, down to the same floor.
        public static float FlightDrainShare(Player player)
        {
            var attackEitrUse = ModifyAttackCosts.GetEffectPercentage(
                player.GetTotalActiveMagicEffectValue(MagicEffectType.ModifyAttackEitrUse, 0.01f));
            return Mathf.Max(attackEitrUse * ReduceEitrCost.GetCostShare(player), ModifyAttackCosts.CostFloor);
        }

        // GetCurrentWeapon answers with her attack while the form is on, so the hands are read the way it reads them.
        public static ItemDrop.ItemData HeldWeapon(Player player)
        {
            var right = player.m_rightItem;
            if (right != null && right.IsWeapon())
            {
                return right;
            }

            var left = player.m_leftItem;
            return left != null && left.IsWeapon() && left.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Torch ? left : null;
        }
    }
}
