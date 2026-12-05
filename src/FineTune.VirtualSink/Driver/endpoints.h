// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - endpoints.h
 *
 * Pin ids of the wave/topology filters and the ENDPOINT_MINIPAIR description
 * that ties a wave filter to its topology filter.
 */
#pragma once

#include "definitions.h"

/* Wave (WaveRT) filter pins */
enum
{
    FT_WAVE_PIN_SINK_SYSTEM   = 0,   /* streaming sink pin: audio engine / exclusive clients */
    FT_WAVE_PIN_BRIDGE_SOURCE = 1    /* bridge pin -> topology filter */
};

/* Topology filter pins */
enum
{
    FT_TOPO_PIN_WAVEOUT_SOURCE = 0,  /* bridge pin <- wave filter */
    FT_TOPO_PIN_LINEOUT_DEST   = 1   /* "physical" speaker connector (KSNODETYPE_SPEAKER) */
};

struct _ENDPOINT_MINIPAIR;

/*
 * Miniport factory. Creates the miniport object, returns its IUnknown with a
 * reference held by the caller.
 */
typedef NTSTATUS (*PFN_FT_CREATE_MINIPORT)(
    _Out_ PUNKNOWN*                         Unknown,
    _In_  PUNKNOWN                          UnknownAdapter,
    _In_  const struct _ENDPOINT_MINIPAIR*  MiniportPair);

typedef struct _ENDPOINT_MINIPAIR
{
    PCWSTR                  TopoName;           /* subdevice name (KS reference string) */
    PCWSTR                  WaveName;
    PFN_FT_CREATE_MINIPORT  TopoCreateCallback;
    PFN_FT_CREATE_MINIPORT  WaveCreateCallback;
    PCFILTER_DESCRIPTOR*    TopoDescriptor;
    PCFILTER_DESCRIPTOR*    WaveDescriptor;
    ULONG                   TopoBridgePin;      /* topology pin that receives the wave bridge */
    ULONG                   WaveBridgePin;      /* wave pin that feeds the topology filter */
    ULONG                   MaxChannels;
    ULONG                   MaxStreams;
} ENDPOINT_MINIPAIR, *PENDPOINT_MINIPAIR;
