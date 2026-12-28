// This file is part of Project Hybrasyl.
// 
// This program is free software; you can redistribute it and/or modify
// it under the terms of the Affero General Public License as published by
// the Free Software Foundation, version 3.
// 
// This program is distributed in the hope that it will be useful, but
// without ANY WARRANTY; without even the implied warranty of MERCHANTABILITY
// or FITNESS FOR A PARTICULAR PURPOSE. See the Affero General Public License
// for more details.
// 
// You should have received a copy of the Affero General Public License along
// with this program. If not, see <http://www.gnu.org/licenses/>.
// 
// (C) 2020-2023 ERISCO, LLC
// 
// For contributors and individual authors please refer to CONTRIBUTORS.MD.

using System;
using System.Linq;
using Hybrasyl.Internals.Logging;
using Hybrasyl.Objects;
using Hybrasyl.Xml.Objects;
using Creature = Hybrasyl.Objects.Creature;

namespace Hybrasyl.Subsystems.Formulas;

// A simple class to hold damage output along with flags / element, which we use elsewhere (specifically statuses)

/// <summary>
///     This class is used to do a variety of numerical calculations, in order to consolidate those into
///     one place. Specifically, healing and damage, are handled here.
/// </summary>
internal static class NumberCruncher
{
    // This is dumb, but it's a consequence of how xsd2code works
    private static double _evalSimple(dynamic simple)
    {
        if (simple is not SimpleQuantity sq)
            throw new InvalidOperationException("Invalid type passed to _evalSimple");
        // Simple damage can either be expressed as a fixed value <Simple>50</Simple> or a min/max <Simple Min="50" Max="100"/>
        if (sq.Value != 0) return sq.Value;
        return Random.Shared.Next((int) sq.Min, (int) (sq.Max + 1));
    }

    // item is null for stat-bonus formulas (CalculateStatBonus passes no item).
    private static double _evalFormula(string formula, ItemObject? item, Creature source)
    {
        if (string.IsNullOrEmpty(formula)) return 0.0;

        try
        {
            return FormulaParser.Eval(formula,
                new FormulaEvaluation { ItemObject = item, Source = source });
        }
        catch (Exception e)
        {
            Game.ReportException(e);
            GameLog.Error(e,
                "NumberCruncher formula error: item {Item}, source {Source}: {Formula}",
                item?.Name ?? "no item", source?.Name ?? "no source", formula);
            return 0;
        }
    }

    // castable/target/source can all be null here (status ticks, stat modifiers, sourceless casts).
    private static double _evalFormula(string formula, Castable? castable, Creature? target, Creature? source)
    {
        if (string.IsNullOrEmpty(formula)) return 0.0;

        try
        {
            return FormulaParser.Eval(formula,
                new FormulaEvaluation { Castable = castable, Target = target, Source = source });
        }
        catch (Exception e)
        {
            Game.ReportException(e);
            GameLog.Error(e,
                "NumberCruncher formula error: castable {Castable}, target {Target}, source {Source}: {Formula}",
                castable?.Name ?? "no castable", target?.Name ?? "no target", source?.Name ?? "no source", formula);
            return 0;
        }
    }

    /// <summary>
    ///     Calculate the damage for a castable.
    /// </summary>
    /// <param name="castable">The castable to use for the calculation</param>
    /// <param name="target">The target of the castable (i.e. the spell/skill target)</param>
    /// <param name="source">The source of the castable (i.e. the caster)</param>
    /// <returns></returns>
    public static DamageOutput CalculateDamage(Castable castable, Creature target, Creature? source = null)
    {
        // Defaults
        double dmg = 1;
        var type = castable.Effects?.Damage?.Type ?? DamageType.Magical;

        if (castable.Effects?.Damage == null)
            return new DamageOutput { Amount = dmg, Type = type, Flags = DamageFlags.None, Element = castable.Element };

        if (castable.Effects.Damage.IsSimple)
        {
            var simple = castable.Effects.Damage.Simple;
            dmg = _evalSimple(simple);
        }
        else
        {
            var formula = castable.Effects.Damage.Formula;
            dmg = _evalFormula(formula, castable, target, source);
        }

        if (source?.Stats.OutboundDamageModifier > 0)
            dmg *= source.Stats.OutboundDamageModifier;
        if (target.Stats.InboundDamageModifier > 0)
            dmg *= target.Stats.InboundDamageModifier;

        return new DamageOutput
        {
            Amount = dmg,
            Type = type,
            Flags = castable.Effects.Damage.Flags,
            Element = castable.Element
        };
    }

    /// <summary>
    ///     Calculate the healing for a castable.
    /// </summary>
    /// <param name="castable">The castable to use for the calculation</param>
    /// <param name="target">The target of the castable (i.e. the spell/skill target)</param>
    /// <param name="source">The source of the castable (i.e. the caster), optional parameter</param>
    /// <returns></returns>
    public static double CalculateHeal(Castable castable, Creature target, Creature? source = null)
    {
        double heal = 0;
        if (castable.Effects?.Heal == null) return heal;

        heal = castable.Effects.Heal.IsSimple
            ? _evalSimple(castable.Effects.Heal.Simple)
            : _evalFormula(castable.Effects.Heal.Formula, castable, target, source);

        if (source?.Stats.OutboundHealModifier > 0)
            heal *= source.Stats.OutboundHealModifier;
        if (target.Stats.InboundHealModifier > 0)
            heal *= target.Stats.InboundHealModifier;

        return heal;
    }


    /// <summary>
    ///     Calculate the damage for a status tick.
    /// </summary>
    /// <param name="castable">Castable responsible for the status</param>
    /// <param name="effect">ModifierEffect structure for the status</param>
    /// <param name="target">Target for the damage (e.g. the player or creature with the status)</param>
    /// <param name="source">Original source of the status</param>
    /// <param name="statusName">The name of the status</param>
    /// <returns></returns>
    public static DamageOutput CalculateDamage(Castable castable, ModifierEffect effect, Creature target,
        Creature source, string statusName)
    {
        // Defaults
        double dmg = 0;
        var type = effect.Damage?.Type ?? DamageType.Magical;

        if (effect.Damage == null)
            return new DamageOutput
                { Amount = dmg, Type = type, Flags = DamageFlags.None, Element = castable.Element };

        // FirstOrDefault, not Where().ToList()[0]: an empty result is an empty list, never
        // null, so the old null check did not guard the indexer and threw whenever the status
        // name matched no Add entry (i.e. any status applied by another route).
        var statusAdd = castable?.Effects?.Statuses?.Add?.FirstOrDefault(predicate: e => e.Value == statusName);
        var intensity = statusAdd?.Intensity ?? 1;

        dmg = effect.Damage.IsSimple
            ? _evalSimple(effect.Damage.Simple)
            : _evalFormula(effect.Damage.Formula, castable, target, source);

        if (source?.Stats.OutboundDamageModifier > 0)
            dmg *= source.Stats.OutboundDamageModifier;
        if (target.Stats.InboundDamageModifier > 0)
            dmg *= target.Stats.InboundDamageModifier;
        if (intensity > 0)
            dmg *= intensity;

        return new DamageOutput
        {
            Amount = dmg,
            Type = type,
            Flags = effect.Damage.Flags,
            Element = castable?.Element ?? ElementType.None
        };
    }

    /// <summary>
    ///     Calculate the healing for a status tick.
    /// </summary>
    /// <param name="castable">Castable responsible for the status</param>
    /// <param name="effect">ModifierEffect structure for the status</param>
    /// <param name="target">Target for the healing (e.g. the player or creature with the status)</param>
    /// <param name="source">Original source of the status</param>
    /// <param name="statusName">The name of the status</param>
    /// <returns></returns>
    public static double CalculateHeal(Castable castable, ModifierEffect effect, Creature target,
        Creature source, string statusName)
    {
        // Defaults
        double heal = 0;

        if (effect?.Heal == null) return heal;

        // See CalculateDamage above: Where().ToList() is never null, so the old guard did not
        // protect the [0] indexer.
        var statusAdd = castable?.Effects?.Statuses?.Add?.FirstOrDefault(predicate: e => e.Value == statusName);
        var intensity = statusAdd?.Intensity ?? 1;

        heal = effect.Heal.IsSimple
            ? _evalSimple(effect.Heal.Simple)
            : _evalFormula(effect.Heal.Formula, castable, target, source);

        if (source?.Stats?.OutboundHealModifier > 0)
            heal *= source.Stats.OutboundHealModifier;
        // Was multiplying by the target's Outbound modifier while gating on Inbound, so a
        // target with inbound > 0 and outbound == 0 had status heals scaled to zero.
        if (target.Stats.InboundHealModifier > 0)
            heal *= target.Stats.InboundHealModifier;

        heal *= intensity;

        return heal;
    }

    /// <summary>
    ///     Calculate the cast cost for a castable, which can also be a formula.
    /// </summary>
    /// <param name="castable">The castable being cast</param>
    /// <param name="target">The target, if applicable, for the castable</param>
    /// <param name="source">The source (caster) for the castable</param>
    /// <returns></returns>
    public static CastCost CalculateCastCost(Castable castable, Creature? target, Creature source)
    {
        if (castable == null) return new CastCost { Mp = 0 };
        var cost = new CastCost();

        if (castable.CastCosts.Count == 0 || !(source is User user)) return cost;

        var costs = castable.CastCosts.Where(predicate: e => e.Class.Contains(user.Class));

        if (!costs.Any())
            costs = castable.CastCosts.Where(predicate: e => e.Class.Count == 0);

        if (!costs.Any())
            return cost;

        var toEvaluate = costs.First();

        if (toEvaluate.Stat?.Hp != null)
            cost.Hp = (uint) _evalFormula(toEvaluate.Stat.Hp, castable, target, source);

        if (toEvaluate.Stat?.Mp != null)
            cost.Mp = (uint) _evalFormula(toEvaluate.Stat.Mp, castable, target, source);

        if (toEvaluate.Gold != null)
            cost.Gold = (uint) _evalFormula(toEvaluate.Gold, castable, target, source);

        if (toEvaluate.Items.Count > 0)
            cost.Items = toEvaluate.Items.Select(selector: x => (x.Quantity, x.Value)).ToList();

        return cost;
    }

    public static StatInfo CalculateStatBonus(Creature source, StatModifiers bonus)
    {
        if (bonus == null)
            return new StatInfo();

        var modifiers = new StatInfo
        {
            BaseStr = (long) _evalFormula(bonus.BaseStr, null, source),
            BaseInt = (long) _evalFormula(bonus.BaseInt, null, source),
            BaseWis = (long) _evalFormula(bonus.BaseWis, null, source),
            BaseCon = (long) _evalFormula(bonus.BaseCon, null, source),
            BaseDex = (long) _evalFormula(bonus.BaseDex, null, source),
            BaseHp = (long) _evalFormula(bonus.BaseHp, null, source),
            BaseMp = (long) _evalFormula(bonus.BaseMp, null, source),
            BaseHit = _evalFormula(bonus.BaseHit, null, source),
            BaseDmg = _evalFormula(bonus.BaseDmg, null, source),
            BaseAc = (long) _evalFormula(bonus.BaseAc, null, source),
            BaseRegen = _evalFormula(bonus.BaseRegen, null, source),
            BaseMr = _evalFormula(bonus.BaseMr, null, source),
            BaseCrit = _evalFormula(bonus.BaseCrit, null, source),
            BaseMagicCrit = _evalFormula(bonus.BaseMagicCrit, null, source),
            BaseInboundDamageToMp = _evalFormula(bonus.BaseInboundDamageToMp, null, source),
            BaseExtraFaith = _evalFormula(bonus.BaseExtraFaith, null, source),
            BaseInboundDamageModifier = _evalFormula(bonus.BaseInboundDamageModifier, null, source),
            BaseOutboundDamageModifier = _evalFormula(bonus.BaseOutboundDamageModifier, null, source),
            BaseInboundHealModifier = _evalFormula(bonus.BaseInboundHealModifier, null, source),
            BaseOutboundHealModifier = _evalFormula(bonus.BaseOutboundHealModifier, null, source),
            BaseReflectMagical = _evalFormula(bonus.BaseReflectMagical, null, source),
            BaseReflectPhysical = _evalFormula(bonus.BaseReflectPhysical, null, source),
            BaseExtraGold = _evalFormula(bonus.BaseExtraGold, null, source),
            BaseDodge = _evalFormula(bonus.BaseDodge, null, source),
            BaseMagicDodge = _evalFormula(bonus.BaseMagicDodge, null, source),
            BaseExtraXp = _evalFormula(bonus.BaseExtraXp, null, source),
            BaseExtraItemFind = _evalFormula(bonus.BaseExtraItemFind, null, source),
            BaseLifeSteal = _evalFormula(bonus.BaseLifeSteal, null, source),
            BaseManaSteal = _evalFormula(bonus.BaseManaSteal, null, source),
            BonusStr = (long) _evalFormula(bonus.BonusStr, null, source),
            BonusInt = (long) _evalFormula(bonus.BonusInt, null, source),
            BonusWis = (long) _evalFormula(bonus.BonusWis, null, source),
            BonusCon = (long) _evalFormula(bonus.BonusCon, null, source),
            BonusDex = (long) _evalFormula(bonus.BonusDex, null, source),
            BonusHp = (long) _evalFormula(bonus.BonusHp, null, source),
            BonusMp = (long) _evalFormula(bonus.BonusMp, null, source),
            BonusHit = _evalFormula(bonus.BonusHit, null, source),
            BonusDmg = _evalFormula(bonus.BonusDmg, null, source),
            BonusAc = (long) _evalFormula(bonus.BonusAc, null, source),
            BonusRegen = _evalFormula(bonus.BonusRegen, null, source),
            BonusMr = _evalFormula(bonus.BonusMr, null, source),
            BonusCrit = _evalFormula(bonus.BonusCrit, null, source),
            BonusMagicCrit = _evalFormula(bonus.BonusMagicCrit, null, source),
            BonusInboundDamageModifier = _evalFormula(bonus.BonusInboundDamageModifier, null, source),
            BonusOutboundDamageModifier = _evalFormula(bonus.BonusOutboundDamageModifier, null, source),
            BonusInboundHealModifier = _evalFormula(bonus.BonusInboundHealModifier, null, source),
            BonusOutboundHealModifier = _evalFormula(bonus.BonusOutboundHealModifier, null, source),
            BonusReflectMagical = _evalFormula(bonus.BonusReflectMagical, null, source),
            BonusReflectPhysical = _evalFormula(bonus.BonusReflectPhysical, null, source),
            BonusExtraGold = _evalFormula(bonus.BonusExtraGold, null, source),
            BonusDodge = _evalFormula(bonus.BonusDodge, null, source),
            BonusMagicDodge = _evalFormula(bonus.BonusMagicDodge, null, source),
            BonusExtraXp = _evalFormula(bonus.BonusExtraXp, null, source),
            BonusExtraItemFind = _evalFormula(bonus.BonusExtraItemFind, null, source),
            BonusLifeSteal = _evalFormula(bonus.BonusLifeSteal, null, source),
            BonusManaSteal = _evalFormula(bonus.BonusManaSteal, null, source),
            BonusInboundDamageToMp = _evalFormula(bonus.BonusInboundDamageToMp, null, source),
            BonusExtraFaith = _evalFormula(bonus.BonusExtraFaith, null, source),
            Shield = _evalFormula(bonus.Shield, null, source)
        };
        return modifiers;
    }

    public static StatInfo CalculateItemModifiers(ItemObject item, Creature source, StatModifiers? effect = null)
    {
        if (effect == null)
            effect = item.Template.Properties.StatModifiers;
        if (effect == null)
            return new StatInfo();

        var modifiers = new StatInfo
        {
            DeltaHp = (long) _evalFormula(effect.CurrentHp, item, source),
            DeltaMp = (long) _evalFormula(effect.CurrentMp, item, source),
            BaseHp = (long) _evalFormula(effect.BaseHp, item, source),
            BaseMp = (long) _evalFormula(effect.BaseMp, item, source),
            BaseStr = (long) _evalFormula(effect.BaseStr, item, source),
            BaseCon = (long) _evalFormula(effect.BaseCon, item, source),
            BaseDex = (long) _evalFormula(effect.BaseDex, item, source),
            BaseInt = (long) _evalFormula(effect.BaseInt, item, source),
            BaseWis = (long) _evalFormula(effect.BaseWis, item, source),
            BaseCrit = _evalFormula(effect.BaseCrit, item, source),
            BaseMagicCrit = _evalFormula(effect.BaseMagicCrit, item, source),
            BaseDodge = _evalFormula(effect.BaseDodge, item, source),
            BaseMagicDodge = _evalFormula(effect.BaseMagicDodge, item, source),
            BaseDmg = _evalFormula(effect.BaseDmg, item, source),
            BaseHit = _evalFormula(effect.BaseHit, item, source),
            BaseAc = (long) _evalFormula(effect.BaseAc, item, source),
            BaseMr = _evalFormula(effect.BaseMr, item, source),
            BaseRegen = _evalFormula(effect.BaseRegen, item, source),
            BaseInboundDamageModifier = _evalFormula(effect.BaseInboundDamageModifier, item, source),
            BaseInboundHealModifier = _evalFormula(effect.BaseInboundHealModifier, item, source),
            BaseOutboundDamageModifier = _evalFormula(effect.BaseOutboundDamageModifier, item, source),
            BaseOutboundHealModifier = _evalFormula(effect.BaseOutboundHealModifier, item, source),
            BaseReflectMagical = _evalFormula(effect.BaseReflectMagical, item, source),
            BaseReflectPhysical = _evalFormula(effect.BaseReflectPhysical, item, source),
            BaseExtraGold = _evalFormula(effect.BaseExtraGold, item, source),
            BaseExtraXp = _evalFormula(effect.BaseExtraXp, item, source),
            BaseExtraItemFind = _evalFormula(effect.BaseExtraItemFind, item, source),
            BaseLifeSteal = _evalFormula(effect.BaseLifeSteal, item, source),
            BaseManaSteal = _evalFormula(effect.BaseManaSteal, item, source),
            BaseInboundDamageToMp = _evalFormula(effect.BaseInboundDamageToMp, item, source),
            BonusHp = (long) _evalFormula(effect.BonusHp, item, source),
            BonusMp = (long) _evalFormula(effect.BonusMp, item, source),
            BonusStr = (long) _evalFormula(effect.BonusStr, item, source),
            BonusCon = (long) _evalFormula(effect.BonusCon, item, source),
            BonusDex = (long) _evalFormula(effect.BonusDex, item, source),
            BonusInt = (long) _evalFormula(effect.BonusInt, item, source),
            BonusWis = (long) _evalFormula(effect.BonusWis, item, source),
            BonusCrit = _evalFormula(effect.BonusCrit, item, source),
            BonusMagicCrit = _evalFormula(effect.BonusMagicCrit, item, source),
            BonusDodge = _evalFormula(effect.BonusDodge, item, source),
            BonusMagicDodge = _evalFormula(effect.BonusMagicDodge, item, source),
            BonusDmg = _evalFormula(effect.BonusDmg, item, source),
            BonusHit = _evalFormula(effect.BonusHit, item, source),
            BonusAc = (long) _evalFormula(effect.BonusAc, item, source),
            BonusMr = _evalFormula(effect.BonusMr, item, source),
            BonusRegen = _evalFormula(effect.BonusRegen, item, source),
            BonusInboundDamageModifier = _evalFormula(effect.BonusInboundDamageModifier, item, source),
            BonusInboundHealModifier = _evalFormula(effect.BonusInboundHealModifier, item, source),
            BonusOutboundDamageModifier = _evalFormula(effect.BonusOutboundDamageModifier, item, source),
            BonusOutboundHealModifier = _evalFormula(effect.BonusOutboundHealModifier, item, source),
            BonusReflectMagical = _evalFormula(effect.BonusReflectMagical, item, source),
            BonusReflectPhysical = _evalFormula(effect.BonusReflectPhysical, item, source),
            BonusExtraFaith = _evalFormula(effect.BonusExtraFaith, item, source),
            BonusExtraGold = _evalFormula(effect.BonusExtraGold, item, source),
            BonusExtraXp = _evalFormula(effect.BonusExtraXp, item, source),
            BonusExtraItemFind = _evalFormula(effect.BonusExtraItemFind, item, source),
            BonusLifeSteal = _evalFormula(effect.BonusLifeSteal, item, source),
            BonusManaSteal = _evalFormula(effect.BonusManaSteal, item, source),
            BonusInboundDamageToMp = _evalFormula(effect.BonusInboundDamageToMp, item, source)
        };

        if (effect.ElementalModifiers is { Count: > 0 })
            modifiers.ElementalModifiers.Apply(effect.ElementalModifiers);

        if (effect.BaseOffensiveElement != ElementType.None)
            modifiers.OffensiveElementOverride = effect.BaseOffensiveElement;
        if (effect.BaseDefensiveElement != ElementType.None)
            modifiers.DefensiveElementOverride = effect.BaseDefensiveElement;

        return modifiers;
    }

    public static double Modify(double val, double intensity)
    {
        if (intensity == 0) return val;
        return val * intensity;
    }

    public static StatInfo CalculateStatusModifiers(Castable castable, double intensity, StatModifiers effect,
        Creature source, Creature? target = null)
    {
        if (effect is null) return new StatInfo();
        var modifiers = new StatInfo
        {
            DeltaHp = (long) Modify(_evalFormula(effect.CurrentHp, castable, target, source), intensity),
            DeltaMp = (long) _evalFormula(effect.CurrentMp, castable, target, source),
            BonusHp = (long) Modify(_evalFormula(effect.BonusHp, castable, target, source), intensity),
            BonusMp = (long) Modify(_evalFormula(effect.BonusMp, castable, target, source), intensity),
            BonusStr = (long) Modify(_evalFormula(effect.BonusStr, castable, target, source), intensity),
            BonusInt = (long) Modify(_evalFormula(effect.BonusInt, castable, target, source), intensity),
            BonusWis = (long) Modify(_evalFormula(effect.BonusWis, castable, target, source), intensity),
            BonusCon = (long) Modify(_evalFormula(effect.BonusCon, castable, target, source), intensity),
            BonusDex = (long) Modify(_evalFormula(effect.BonusDex, castable, target, source), intensity),
            BonusCrit = Modify(_evalFormula(effect.BonusCrit, castable, target, source), intensity),
            BonusMagicCrit = Modify(_evalFormula(effect.BonusMagicCrit, castable, target, source), intensity),
            BonusDmg = Modify(_evalFormula(effect.BonusDmg, castable, target, source), intensity),
            BonusHit = Modify(_evalFormula(effect.BonusHit, castable, target, source), intensity),
            BonusAc = (long) Modify(_evalFormula(effect.BonusAc, castable, target, source), intensity),
            BonusMr = Modify(_evalFormula(effect.BonusMr, castable, target, source), intensity),
            BonusRegen = Modify(_evalFormula(effect.BonusRegen, castable, target, source), intensity),
            BonusInboundDamageModifier =
                Modify(_evalFormula(effect.BonusInboundDamageModifier, castable, target, source), intensity),
            BonusInboundHealModifier = Modify(_evalFormula(effect.BonusInboundHealModifier, castable, target, source),
                intensity),
            BonusOutboundDamageModifier =
                Modify(_evalFormula(effect.BonusOutboundDamageModifier, castable, target, source), intensity),
            BonusOutboundHealModifier = Modify(_evalFormula(effect.BonusOutboundHealModifier, castable, target, source),
                intensity),
            BonusReflectMagical = Modify(_evalFormula(effect.BonusReflectMagical, castable, target, source), intensity),
            BonusReflectPhysical =
                Modify(_evalFormula(effect.BonusReflectPhysical, castable, target, source), intensity),
            BonusExtraGold = Modify(_evalFormula(effect.BonusExtraGold, castable, target, source), intensity),
            BonusDodge = Modify(_evalFormula(effect.BonusDodge, castable, target, source), intensity),
            BonusMagicDodge = Modify(_evalFormula(effect.BonusMagicDodge, castable, target, source), intensity),
            BonusExtraXp = Modify(_evalFormula(effect.BonusExtraXp, castable, target, source), intensity),
            BonusExtraItemFind = Modify(_evalFormula(effect.BonusExtraItemFind, castable, target, source), intensity),
            BonusExtraFaith = Modify(_evalFormula(effect.BonusExtraFaith, castable, target, source), intensity),
            BonusLifeSteal = Modify(_evalFormula(effect.BonusLifeSteal, castable, target, source), intensity),
            BonusManaSteal = Modify(_evalFormula(effect.BonusManaSteal, castable, target, source), intensity),
            Shield = Modify(_evalFormula(effect.Shield, castable, target, source), intensity)
        };

        modifiers.ElementalModifiers.Apply(effect.ElementalModifiers);

        if (effect.BaseOffensiveElement != ElementType.None)
            modifiers.OffensiveElementOverride = effect.BaseOffensiveElement;
        if (effect.BaseDefensiveElement != ElementType.None)
            modifiers.DefensiveElementOverride = effect.BaseDefensiveElement;

        return modifiers;
    }
}