// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Tests;

public class VolumeMappingTests
{
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.5, 0.25)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.5, 1.0)]
    [InlineData(-0.2, 0.0)]
    [InlineData(0.1, 0.01)]
    public void SliderToGain_IsSquareLaw(double slider, double gain)
        => Assert.Equal(gain, VolumeMapping.SliderToGain(slider), 12);

    [Fact]
    public void SliderToGain_HalfIsAboutMinus12dB()
        => Assert.Equal(-12.04, VolumeMapping.GainToDecibels(VolumeMapping.SliderToGain(0.5)), 2);

    [Fact]
    public void SliderToGain_NaN_IsZero() => Assert.Equal(0.0, VolumeMapping.SliderToGain(double.NaN));

    [Theory]
    [InlineData(0.25, 0.5)]
    [InlineData(1.0, 1.0)]
    [InlineData(4.0, 1.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(-1.0, 0.0)]
    public void GainToSlider_IsSqrt(double gain, double slider)
        => Assert.Equal(slider, VolumeMapping.GainToSlider(gain), 12);

    [Fact]
    public void RoundTrip_IsIdentityOnUnitInterval()
    {
        for (int i = 0; i <= 100; i++)
        {
            double s = i / 100.0;
            Assert.Equal(s, VolumeMapping.GainToSlider(VolumeMapping.SliderToGain(s)), 12);
        }
    }

    [Theory]
    [InlineData(BoostLevel.X1, 0.25)]
    [InlineData(BoostLevel.X2, 0.5)]
    [InlineData(BoostLevel.X3, 0.75)]
    [InlineData(BoostLevel.X4, 1.0)]
    public void EffectiveGain_MultipliesBoost(BoostLevel boost, double expected)
        => Assert.Equal(expected, VolumeMapping.EffectiveGain(0.5, boost), 12);

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.005, 1)]
    [InlineData(0.504, 50)]
    [InlineData(0.5051, 51)]
    [InlineData(1.0, 100)]
    [InlineData(2.0, 100)]
    public void ToPercent_RoundsHalfAwayFromZero(double slider, int percent)
        => Assert.Equal(percent, VolumeMapping.ToPercent(slider));

    [Fact]
    public void FromPercent_Clamps()
    {
        Assert.Equal(0.42, VolumeMapping.FromPercent(42), 12);
        Assert.Equal(1.0, VolumeMapping.FromPercent(250));
        Assert.Equal(0.0, VolumeMapping.FromPercent(-5));
    }

    [Fact]
    public void BoostLevel_CyclesOneToFour()
    {
        Assert.Equal(BoostLevel.X2, BoostLevel.X1.Next());
        Assert.Equal(BoostLevel.X3, BoostLevel.X2.Next());
        Assert.Equal(BoostLevel.X4, BoostLevel.X3.Next());
        Assert.Equal(BoostLevel.X1, BoostLevel.X4.Next());
        Assert.Equal("3x", BoostLevel.X3.Label());
        Assert.Equal(BoostLevel.X2, BoostLevelExtensions.FromMultiplier(1.5));
        Assert.Equal(BoostLevel.X4, BoostLevelExtensions.FromMultiplier(9));
        Assert.Equal(BoostLevel.X1, BoostLevelExtensions.FromMultiplier(double.NaN));
    }
}

public class VolumeStateTests
{
    private const double Normal = 0.0625;

    [Fact]
    public void StepUp_SnapsToNextGridPoint()
    {
        var s = new VolumeState(0.53, false).Stepped(+1, Normal);
        Assert.Equal(0.5625, s.Volume, 9);
        Assert.False(s.Muted);
    }

    [Fact]
    public void StepUp_FromGridPoint_AddsOneStep()
        => Assert.Equal(0.5625, new VolumeState(0.5, false).Stepped(+1, Normal).Volume, 9);

    [Fact]
    public void StepUp_WhileMuted_Unmutes()
    {
        var s = new VolumeState(0.5, true).Stepped(+1, Normal);
        Assert.False(s.Muted);
        Assert.Equal(0.5625, s.Volume, 9);
    }

    [Fact]
    public void StepDown_ToZero_AutoMutes()
    {
        var s = new VolumeState(0.0625, false).Stepped(-1, Normal);
        Assert.True(s.Muted);
        Assert.Equal(0.0, s.Volume);
    }

    [Fact]
    public void StepDown_SnapsToPreviousGridPoint()
        => Assert.Equal(0.5, new VolumeState(0.53, false).Stepped(-1, Normal).Volume, 9);

    [Fact]
    public void StepUp_ClampsAtOne()
        => Assert.Equal(1.0, new VolumeState(0.99, false).Stepped(+1, 0.125).Volume, 9);

    [Fact]
    public void SteppedLinear_UsesExactStepAndKeepsMute()
    {
        var s = new VolumeState(0.53, true).SteppedLinear(+1, 0.05);
        Assert.Equal(0.58, s.Volume, 9);
        Assert.True(s.Muted);
        Assert.Equal(0.0, new VolumeState(0.02, false).SteppedLinear(-1, 0.05).Volume);
    }

    [Theory]
    [InlineData(VolumeHotkeyStep.Coarse, 0.125, "Coarse (12.5%)")]
    [InlineData(VolumeHotkeyStep.Normal, 0.0625, "Normal (6.25%)")]
    [InlineData(VolumeHotkeyStep.Fine, 0.03125, "Fine (3.13%)")]
    [InlineData(VolumeHotkeyStep.ExtraFine, 0.015625, "Extra-Fine (1.56%)")]
    public void HotkeySteps_MatchSpec(VolumeHotkeyStep step, double fraction, string label)
    {
        Assert.Equal(fraction, step.Fraction());
        Assert.Equal(label, step.DisplayName());
    }

    [Theory]
    [InlineData(12.5, VolumeHotkeyStep.Coarse)]
    [InlineData(0.0625, VolumeHotkeyStep.Normal)]
    [InlineData(3.13, VolumeHotkeyStep.Fine)]
    [InlineData(1.5, VolumeHotkeyStep.ExtraFine)]
    public void HotkeyStep_FromLegacyNumber(double value, VolumeHotkeyStep expected)
        => Assert.Equal(expected, VolumeHotkeyStepExtensions.FromNumber(value));

    [Theory]
    [InlineData(0.0, false, 0)]
    [InlineData(0.2, false, 1)]
    [InlineData(0.33, false, 1)]
    [InlineData(0.34, false, 2)]
    [InlineData(0.66, false, 2)]
    [InlineData(0.67, false, 3)]
    [InlineData(0.9, true, 0)]
    public void HudSpeakerLevel_Buckets(double volume, bool muted, int level)
        => Assert.Equal(level, HudStyleExtensions.SpeakerLevel(volume, muted));

    [Fact]
    public void PopupAndHudMetrics_MatchSpec()
    {
        Assert.Equal(new PopupSizeMetrics(470, 12, 560), PopupSize.Compact.Metrics());
        Assert.Equal(new PopupSizeMetrics(510, 16, 660), PopupSize.Comfortable.Metrics());
        Assert.Equal(new PopupSizeMetrics(560, 20, 760), PopupSize.Spacious.Metrics());
        Assert.Equal(new HudMetrics(300, 72, 22, false), HudStyle.Tahoe.Metrics());
        Assert.Equal(new HudMetrics(200, 200, 16, true), HudStyle.Classic.Metrics());
        Assert.Equal(TimeSpan.FromMilliseconds(1100), HudStyleExtensions.AutoHideDelay);
    }

    [Theory]
    [InlineData(0.0, false, SpeakerIconLevel.Zero)]
    [InlineData(0.33, false, SpeakerIconLevel.Low)]
    [InlineData(0.34, false, SpeakerIconLevel.Mid)]
    [InlineData(0.67, false, SpeakerIconLevel.High)]
    [InlineData(0.5, true, SpeakerIconLevel.Muted)]
    public void TraySpeakerIconLevel(double volume, bool muted, SpeakerIconLevel expected)
        => Assert.Equal(expected, SpeakerIconLevelHelper.From(volume, muted));
}
