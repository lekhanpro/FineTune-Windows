// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Jam Room state machine (JamRoomService).</summary>
public enum JamRoomState
{
    Idle = 0,
    Starting = 1,
    Live = 2,
    Recording = 3,
    Error = 4,
}
