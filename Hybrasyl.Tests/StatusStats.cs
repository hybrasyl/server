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

using Hybrasyl.Objects;
using Hybrasyl.Subsystems.Formulas;
using Hybrasyl.Subsystems.Statuses;
using Hybrasyl.Xml.Objects;
using System;
using System.Collections.Generic;
using Xunit;

namespace Hybrasyl.Tests;

/// <summary>The stat changes of a status (HS-1612).</summary>
[Collection("Hybrasyl")]
public class StatusStats
{
    private const int Precision = 9;

    // The stats that are a fraction, by the name that the test statuses of the world use.
    private static readonly Dictionary<string, Func<StatInfo, double>> FractionStats = new()
    {
        ["Crit"] = s => s.BonusCrit,
        ["MagicCrit"] = s => s.BonusMagicCrit,
        ["Dmg"] = s => s.BonusDmg,
        ["Hit"] = s => s.BonusHit,
        ["Mr"] = s => s.BonusMr,
        ["Regen"] = s => s.BonusRegen,
        ["Dodge"] = s => s.BonusDodge,
        ["MagicDodge"] = s => s.BonusMagicDodge,
        ["InboundDamageModifier"] = s => s.BonusInboundDamageModifier,
        ["InboundHealModifier"] = s => s.BonusInboundHealModifier,
        ["OutboundDamageModifier"] = s => s.BonusOutboundDamageModifier,
        ["OutboundHealModifier"] = s => s.BonusOutboundHealModifier,
        ["ReflectMagical"] = s => s.BonusReflectMagical,
        ["ReflectPhysical"] = s => s.BonusReflectPhysical,
        ["ExtraGold"] = s => s.BonusExtraGold,
        ["ExtraXp"] = s => s.BonusExtraXp,
        ["ExtraItemFind"] = s => s.BonusExtraItemFind,
        ["ExtraFaith"] = s => s.BonusExtraFaith,
        ["LifeSteal"] = s => s.BonusLifeSteal,
        ["ManaSteal"] = s => s.BonusManaSteal
    };

    private static readonly Dictionary<string, Func<StatInfo, double>> WholeStats = new()
    {
        ["Str"] = s => s.BonusStr,
        ["Int"] = s => s.BonusInt,
        ["Wis"] = s => s.BonusWis,
        ["Con"] = s => s.BonusCon,
        ["Dex"] = s => s.BonusDex,
        ["Ac"] = s => s.BonusAc
    };

    public StatusStats(HybrasylFixture fixture)
    {
        Fixture = fixture;
        Fixture.ResetTestUserStats();
    }

    private HybrasylFixture Fixture { get; }

    public static TheoryData<string, double> StatusChanges()
    {
        var data = new TheoryData<string, double>();
        foreach (var (stats, amount) in new[] { (FractionStats, 0.1), (WholeStats, 10.0) })
        foreach (var stat in stats.Keys)
        {
            data.Add($"TestPlus{stat}", amount);
            data.Add($"TestMinus{stat}", -amount);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(StatusChanges))]
    public void AStatusChangesItsStatUntilItEnds(string name, double amount)
    {
        var user = Fixture.TestUser;
        Assert.True(Game.World.WorldData.TryGetValue<Xml.Objects.Status>(name, out var xml), $"{name} not found");
        var stat = name.Replace("TestPlus", "").Replace("TestMinus", "");
        var read = FractionStats.TryGetValue(stat, out var fraction) ? fraction : WholeStats[stat];
        var status = new CreatureStatus(xml, user, null, user);

        Assert.True(user.ApplyStatus(status));
        Assert.Equal(amount, read(user.Stats), Precision);

        Assert.True(user.RemoveStatus(status.Icon));
        Assert.Equal(0, read(user.Stats), Precision);
    }

    [Fact]
    public void TheIntensityScalesAFraction()
    {
        var modifiers = Calculate(new StatModifiers { BonusHit = "0.02", BonusCrit = "0.05" }, 1.5);

        Assert.Equal(0.03, modifiers.BonusHit, Precision);
        Assert.Equal(0.075, modifiers.BonusCrit, Precision);
    }

    [Fact]
    public void AnIntensityOfZeroKeepsTheValue() =>
        Assert.Equal(0.02, Calculate(new StatModifiers { BonusHit = "0.02" }, 0).BonusHit, Precision);

    [Fact]
    public void AWholeStatDropsItsFraction()
    {
        var modifiers = Calculate(new StatModifiers { BonusStr = "5", BonusAc = "-5" }, 1.5);

        Assert.Equal(7, modifiers.BonusStr);
        Assert.Equal(-7, modifiers.BonusAc);
    }

    [Fact]
    public void AShieldKeepsItsFraction() =>
        Assert.Equal(37.5, Calculate(new StatModifiers { Shield = "25" }, 1.5).Shield, Precision);

    private StatInfo Calculate(StatModifiers effect, double intensity) =>
        NumberCruncher.CalculateStatusModifiers(null!, intensity, effect, Fixture.TestUser, Fixture.TestUser);
}
