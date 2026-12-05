// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - minipairs.h
 *
 * The single endpoint this adapter exposes: one WaveRT render filter paired
 * with one topology filter. Include ONLY from adapter.cpp (defines statics).
 */
#pragma once

#include "endpoints.h"
#include "minwavert.h"
#include "mintopo.h"
#include "speakerwavtable.h"
#include "speakertopotable.h"

static ENDPOINT_MINIPAIR g_FtSpeakerMiniports =
{
    FT_TOPO_SUBDEVICE_NAME,                 /* TopoName  ("TopologySpeaker") */
    FT_WAVE_SUBDEVICE_NAME,                 /* WaveName  ("WaveSpeaker") */
    CreateMiniportTopology,                 /* TopoCreateCallback */
    CreateMiniportWaveRT,                   /* WaveCreateCallback */
    &FtTopoMiniportFilterDescriptor,        /* TopoDescriptor */
    &FtWaveMiniportFilterDescriptor,        /* WaveDescriptor */
    FT_TOPO_PIN_WAVEOUT_SOURCE,             /* TopoBridgePin */
    FT_WAVE_PIN_BRIDGE_SOURCE,              /* WaveBridgePin */
    FT_MAX_CHANNELS,                        /* MaxChannels */
    FT_MAX_RENDER_STREAMS                   /* MaxStreams */
};
