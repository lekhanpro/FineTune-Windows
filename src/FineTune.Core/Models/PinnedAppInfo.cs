// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>Display metadata for pinned / ignored apps so they can be shown while not running.</summary>
public sealed class PinnedAppInfo
{
    [JsonPropertyName("persistenceIdentifier")]
    public string PersistenceIdentifier { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("exePath")]
    public string? ExePath { get; set; }

    public PinnedAppInfo Clone() => new() { PersistenceIdentifier = PersistenceIdentifier, DisplayName = DisplayName, ExePath = ExePath };
}
