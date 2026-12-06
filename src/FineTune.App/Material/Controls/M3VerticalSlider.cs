// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Material;

/// <summary>
/// Vertical Material 3 Expressive slider (EQ bands): value grows upwards, 12 dp track, 44 dp wide, value bubble to the
/// left of the handle. Same API, input and automation as <see cref="M3Slider"/> (see <see cref="M3SliderBase"/>);
/// Up / Right increase, Down / Left decrease.
/// </summary>
public sealed partial class M3VerticalSlider : M3SliderBase
{
    public M3VerticalSlider() : base(vertical: true) { }
}
