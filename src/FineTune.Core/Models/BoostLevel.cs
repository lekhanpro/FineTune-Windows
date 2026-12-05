// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>Digital boost multiplier. Cycles 1x → 2x → 3x → 4x → 1x. Serialized as a JSON number 1..4.</summary>
[JsonConverter(typeof(BoostLevelJsonConverter))]
public enum BoostLevel
{
    X1 = 1,
    X2 = 2,
    X3 = 3,
    X4 = 4,
}

public static class BoostLevelExtensions
{
    public static IReadOnlyList<BoostLevel> All { get; } = new[] { BoostLevel.X1, BoostLevel.X2, BoostLevel.X3, BoostLevel.X4 };

    public static BoostLevel Normalize(this BoostLevel level) => level switch
    {
        BoostLevel.X1 or BoostLevel.X2 or BoostLevel.X3 or BoostLevel.X4 => level,
        _ => BoostLevel.X1,
    };

    public static double Multiplier(this BoostLevel level) => (int)level.Normalize();

    /// <summary>1x → 2x → 3x → 4x → 1x.</summary>
    public static BoostLevel Next(this BoostLevel level) => level.Normalize() switch
    {
        BoostLevel.X1 => BoostLevel.X2,
        BoostLevel.X2 => BoostLevel.X3,
        BoostLevel.X3 => BoostLevel.X4,
        _ => BoostLevel.X1,
    };

    /// <summary>"1x", "2x", "3x", "4x".</summary>
    public static string Label(this BoostLevel level) => ((int)level.Normalize()).ToString(CultureInfo.InvariantCulture) + "x";

    public static bool IsBoosted(this BoostLevel level) => level.Normalize() != BoostLevel.X1;

    /// <summary>Nearest level for an arbitrary multiplier (clamped to 1..4; NaN → 1x).</summary>
    public static BoostLevel FromMultiplier(double multiplier)
    {
        if (double.IsNaN(multiplier) || multiplier <= 1.0) return BoostLevel.X1;
        if (multiplier >= 4.0) return BoostLevel.X4;
        return (BoostLevel)(int)Math.Round(multiplier, MidpointRounding.AwayFromZero);
    }
}

/// <summary>Reads 1, 2.0, "2", "2x", "x2"; writes an integer 1..4.</summary>
public sealed class BoostLevelJsonConverter : JsonConverter<BoostLevel>
{
    public override BoostLevel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return BoostLevelExtensions.FromMultiplier(reader.GetDouble());
            case JsonTokenType.String:
            {
                string text = (reader.GetString() ?? string.Empty).Trim().Trim('x', 'X').Trim();
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    ? BoostLevelExtensions.FromMultiplier(v)
                    : BoostLevel.X1;
            }
            case JsonTokenType.Null:
                return BoostLevel.X1;
            default:
                throw new JsonException($"Unexpected token {reader.TokenType} for BoostLevel.");
        }
    }

    public override void Write(Utf8JsonWriter writer, BoostLevel value, JsonSerializerOptions options)
        => writer.WriteNumberValue((int)value.Normalize());
}
