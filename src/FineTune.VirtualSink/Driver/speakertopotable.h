// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune Audio Sink - speakertopotable.h
// Static KS description of the topology filter:
//   [0] WAVEOUT_SOURCE (bridge, in) ----------------> [1] LINEOUT_DEST (KSNODETYPE_SPEAKER, out)
// No volume/mute nodes: Windows applies endpoint volume in software, which is
// irrelevant because the samples are discarded anyway. The endpoint therefore
// shows up as "Speakers (FineTune Audio Sink)" - the device-interface friendly
// name from the INF supplies the "FineTune Audio Sink" part.
// Included ONLY by minipairs.h (adapter.cpp).
#pragma once

#include "endpoints.h"

static KSDATARANGE FtTopoPinDataRangesBridge[] = {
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

static PKSDATARANGE FtTopoPinDataRangePointersBridge[] = {
    &FtTopoPinDataRangesBridge[0]
};

static PCPIN_DESCRIPTOR FtTopoMiniportPins[] = {
    /* FT_TOPO_PIN_WAVEOUT_SOURCE */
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
            SIZEOF_ARRAY(FtTopoPinDataRangePointersBridge),
            FtTopoPinDataRangePointersBridge,
            KSPIN_DATAFLOW_IN,
            KSPIN_COMMUNICATION_NONE,
            &KSCATEGORY_AUDIO,
            NULL,
            0
        }
    },
    /* FT_TOPO_PIN_LINEOUT_DEST */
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
            SIZEOF_ARRAY(FtTopoPinDataRangePointersBridge),
            FtTopoPinDataRangePointersBridge,
            KSPIN_DATAFLOW_OUT,
            KSPIN_COMMUNICATION_NONE,
            &KSNODETYPE_SPEAKER,
            NULL,
            0
        }
    }
};

static PCCONNECTION_DESCRIPTOR FtTopoMiniportConnections[] = {
    { PCFILTER_NODE, FT_TOPO_PIN_WAVEOUT_SOURCE, PCFILTER_NODE, FT_TOPO_PIN_LINEOUT_DEST }
};

// No separate categories array - use defaults (audio, render, capture) via
// PCFILTER_DESCRIPTOR CategoryCount=0, Categories=NULL
// This matches the SysVAD pattern where CategoryCount=0, Categories=NULL means "use defaults"
// AutomationTable is NULL - PortCls handles terminal topology categories via KSPIN descriptors

static PCFILTER_DESCRIPTOR FtTopoMiniportFilterDescriptor = {
    0,                                              /* Version */
    NULL,                                           /* AutomationTable */
    sizeof(PCPIN_DESCRIPTOR),                       /* PinSize */
    SIZEOF_ARRAY(FtTopoMiniportPins),               /* PinCount */
    FtTopoMiniportPins,                             /* Pins */
    sizeof(PCNODE_DESCRIPTOR),                      /* NodeSize */
    0,                                              /* NodeCount */
    NULL,                                           /* Nodes */
    SIZEOF_ARRAY(FtTopoMiniportConnections),        /* ConnectionCount */
    FtTopoMiniportConnections,                      /* Connections */
    0,                                              /* CategoryCount */
    NULL                                            /* Categories */
};