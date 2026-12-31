// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - speakerwavtable.h
 *
 * Static KS description of the WaveRT filter:
 *
 *   [0] SINK_SYSTEM (streaming, in)  ------------------>  [1] BRIDGE_SOURCE (out)
 *
 * No nodes: the stream is discarded, so there is nothing to describe between
 * the two pins. Included ONLY by minipairs.h (adapter.cpp).
 */
#pragma once

#include "endpoints.h"
#include "minwavert.h"

/* Streaming pin data ranges: PCM 16..32 bit and IEEE float 32 bit,
   2..8 channels, 44.1..192 kHz. FtIsFormatSupported() narrows this to the
   discrete rates/depths we actually accept. */
static KSDATARANGE_AUDIO FtWavePinDataRangesStream[] =
{
    {
        {
            sizeof(KSDATARANGE_AUDIO),
            0,
            0,
            0,
            STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO),
            STATICGUIDOF(KSDATAFORMAT_SUBTYPE_PCM),
            STATICGUIDOF(KSDATAFORMAT_SPECIFIER_WAVEFORMATEX)
        },
        FT_MAX_CHANNELS,
        FT_MIN_BITS_PER_SAMPLE,
        FT_MAX_BITS_PER_SAMPLE,
        FT_MIN_SAMPLE_RATE,
        FT_MAX_SAMPLE_RATE
    },
    {
        {
            sizeof(KSDATARANGE_AUDIO),
            0,
            0,
            0,
            STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO),
            STATICGUIDOF(KSDATAFORMAT_SUBTYPE_IEEE_FLOAT),
            STATICGUIDOF(KSDATAFORMAT_SPECIFIER_WAVEFORMATEX)
        },
        FT_MAX_CHANNELS,
        32,
        32,
        FT_MIN_SAMPLE_RATE,
        FT_MAX_SAMPLE_RATE
    }
};

static PKSDATARANGE FtWavePinDataRangePointersStream[] =
{
    PKSDATARANGE(&FtWavePinDataRangesStream[0]),
    PKSDATARANGE(&FtWavePinDataRangesStream[1])
};

/* Analog bridge range (never streamed, only describes the connection). */
static KSDATARANGE FtWavePinDataRangesBridge[] =
{
    {
        sizeof(KSDATARANGE),
        0,
        0,
        0,
        STATICGUIDOF(KSDATAFORMAT_TYPE_AUDIO),
        STATICGUIDOF(KSDATAFORMAT_SUBTYPE_ANALOG),
        STATICGUIDOF(KSDATAFORMAT_SPECIFIER_NONE)
    }
};

static PKSDATARANGE FtWavePinDataRangePointersBridge[] =
{
    &FtWavePinDataRangesBridge[0]
};

static PCPIN_DESCRIPTOR FtWaveMiniportPins[] =
{
    /* FT_WAVE_PIN_SINK_SYSTEM */
    {
        FT_MAX_RENDER_STREAMS,                          /* MaxGlobalInstanceCount */
        FT_MAX_RENDER_STREAMS,                          /* MaxFilterInstanceCount */
        0,                                              /* MinFilterInstanceCount */
        NULL,                                           /* AutomationTable */
        {
            0,                                          /* InterfacesCount */
            NULL,                                       /* Interfaces */
            0,                                          /* MediumsCount */
            NULL,                                       /* Mediums */
            SIZEOF_ARRAY(FtWavePinDataRangePointersStream),
            FtWavePinDataRangePointersStream,
            KSPIN_DATAFLOW_IN,
            KSPIN_COMMUNICATION_SINK,
            &KSCATEGORY_AUDIO,                          /* Category */
            NULL,                                       /* Name */
            0                                           /* Reserved */
        }
    },
    /* FT_WAVE_PIN_BRIDGE_SOURCE */
    {
        0,
        0,
        0,
        NULL,
        {
            0,
            NULL,
            0,
            NULL,
            SIZEOF_ARRAY(FtWavePinDataRangePointersBridge),
            FtWavePinDataRangePointersBridge,
            KSPIN_DATAFLOW_OUT,
            KSPIN_COMMUNICATION_NONE,
            &KSCATEGORY_AUDIO,
            NULL,
            0
        }
    }
};

static PCCONNECTION_DESCRIPTOR FtWaveMiniportConnections[] =
{
    { PCFILTER_NODE, FT_WAVE_PIN_SINK_SYSTEM, PCFILTER_NODE, FT_WAVE_PIN_BRIDGE_SOURCE }
};

static PCPROPERTY_ITEM FtWaveFilterProperties[] =
{
    {
        &KSPROPSETID_Pin,
        KSPROPERTY_PIN_PROPOSEDATAFORMAT,
        KSPROPERTY_TYPE_SET | KSPROPERTY_TYPE_BASICSUPPORT,
        PropertyHandler_WaveFilter
    }
};

DEFINE_PCAUTOMATION_TABLE_PROP(FtWaveFilterAutomation, FtWaveFilterProperties);

// Categories are set via KSPIN descriptors (KSCATEGORY_AUDIO on pins)
// and INF AddInterface lines; use defaults via CategoryCount=0, Categories=NULL
// to let PortCls/AEB use the interface-registered categories.

static PCFILTER_DESCRIPTOR FtWaveMiniportFilterDescriptor =
{
    0,                                              /* Version */
    &FtWaveFilterAutomation,                        /* AutomationTable */
    sizeof(PCPIN_DESCRIPTOR),                       /* PinSize */
    SIZEOF_ARRAY(FtWaveMiniportPins),               /* PinCount */
    FtWaveMiniportPins,                             /* Pins */
    sizeof(PCNODE_DESCRIPTOR),                      /* NodeSize */
    0,                                              /* NodeCount */
    NULL,                                           /* Nodes */
    SIZEOF_ARRAY(FtWaveMiniportConnections),        /* ConnectionCount */
    FtWaveMiniportConnections,                      /* Connections */
    0,                                              /* CategoryCount */
    NULL                                            /* Categories - use defaults */
};
