// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune for Windows - FineTune Audio Sink (virtual WaveRT null render endpoint)
 *
 * definitions.h - shared kernel includes, constants, pool tags and trace macros.
 *
 * Architecture derived from the Microsoft SysVAD sample (MS-PL), reduced to a
 * single render-only endpoint whose audio is discarded.
 */
#pragma once

/* We supply our own global new/delete (NewDelete.cpp); tell stdunk.h not to. */
#ifndef _NEW_DELETE_OPERATORS_
#define _NEW_DELETE_OPERATORS_
#endif

#include <portcls.h>   /* pulls in wdm.h, ks.h, ksmedia.h, punknown.h */
#include <stdunk.h>

#include "NewDelete.h"

/* ------------------------------------------------------------------------- */
/* Pool tag: shows up as "FTSk" in !poolused.                                 */
/* ------------------------------------------------------------------------- */
#define FT_POOLTAG                      'kSTF'

/* ------------------------------------------------------------------------- */
/* Endpoint capabilities                                                     */
/* ------------------------------------------------------------------------- */
#define FT_MIN_CHANNELS                 2
#define FT_MAX_CHANNELS                 8
#define FT_MIN_SAMPLE_RATE              44100
#define FT_MAX_SAMPLE_RATE              192000
#define FT_MIN_BITS_PER_SAMPLE          16
#define FT_MAX_BITS_PER_SAMPLE          32
#define FT_DEFAULT_SAMPLE_RATE          48000

/* Max simultaneous streams on the system render pin (shared-mode engine
   OR one exclusive-mode client). */
#define FT_MAX_RENDER_STREAMS           1

/* Number of PortCls subdevices this adapter registers (wave + topology). */
#define FT_MAX_MINIPORTS                2

/* Subdevice / KS reference-string names; must match the INF AddInterface lines. */
#define FT_WAVE_SUBDEVICE_NAME          L"WaveSpeaker"
#define FT_TOPO_SUBDEVICE_NAME          L"TopologySpeaker"

/* WAVEFORMATEX tags (defined locally so we do not depend on mmreg.h guards). */
#define FT_WAVE_FORMAT_PCM              0x0001
#define FT_WAVE_FORMAT_IEEE_FLOAT       0x0003
#define FT_WAVE_FORMAT_EXTENSIBLE       0xFFFE

/* 100-ns units per second (KeQueryPerformanceCounter conversions / ExSetTimer). */
#define FT_HNS_PER_SECOND               10000000ULL

/* Minimum notification period we will program (0.5 ms) to avoid DPC storms. */
#define FT_MIN_NOTIFICATION_PERIOD_HNS  5000LL

#ifndef SIZEOF_ARRAY
#define SIZEOF_ARRAY(ar)                (sizeof(ar) / sizeof((ar)[0]))
#endif

/* ------------------------------------------------------------------------- */
/* Tracing (checked builds only). Always pass the format string as the first */
/* variadic argument so no trailing-comma issue arises.                      */
/* ------------------------------------------------------------------------- */
#if DBG
#define FT_LOG(...)  ((void)DbgPrintEx(DPFLTR_IHVAUDIO_ID, DPFLTR_INFO_LEVEL, __VA_ARGS__))
#define FT_ERR(...)  ((void)DbgPrintEx(DPFLTR_IHVAUDIO_ID, DPFLTR_ERROR_LEVEL, __VA_ARGS__))
#else
#define FT_LOG(...)  ((void)0)
#define FT_ERR(...)  ((void)0)
#endif

/* ------------------------------------------------------------------------- */
/* KSDATAFORMAT followed by a WAVEFORMATEXTENSIBLE (local definition so we do */
/* not depend on the ksmedia.h version providing                              */
/* KSDATAFORMAT_WAVEFORMATEXTENSIBLE).                                        */
/* ------------------------------------------------------------------------- */
typedef struct _FT_KSDATAFORMAT_WFEXT
{
    KSDATAFORMAT         DataFormat;
    WAVEFORMATEXTENSIBLE WaveFormatExt;
} FT_KSDATAFORMAT_WFEXT, *PFT_KSDATAFORMAT_WFEXT;
