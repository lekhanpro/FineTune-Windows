// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - kshelper.h
 *
 * Format validation, data-range intersection and property helpers shared by
 * the miniports. All functions are non-paged and callable at <= DISPATCH_LEVEL.
 */
#pragma once

#include "definitions.h"

/* Returns the WAVEFORMATEX that follows a KSDATAFORMAT whose specifier is
   KSDATAFORMAT_SPECIFIER_WAVEFORMATEX, or NULL when the format is malformed.
   FormatBufferSize is the number of readable bytes at DataFormat. */
PWAVEFORMATEX FtGetWaveFormatEx(_In_ PKSDATAFORMAT DataFormat, _In_ ULONG FormatBufferSize);

/* TRUE when Rate is one of 44100 / 48000 / 96000 / 192000. */
BOOLEAN FtIsSupportedSampleRate(_In_ ULONG Rate);

/* Standard channel mask for 2/4/6/8 channels (0 for anything else). */
ULONG FtDefaultChannelMask(_In_ ULONG Channels);

/*
 * Full validation of a render format against what the sink accepts:
 *   - KSDATAFORMAT_TYPE_AUDIO + KSDATAFORMAT_SPECIFIER_WAVEFORMATEX
 *   - WAVE_FORMAT_PCM / WAVE_FORMAT_IEEE_FLOAT (stereo) or WAVE_FORMAT_EXTENSIBLE
 *     with SubFormat PCM / IEEE_FLOAT and 2, 4, 6 or 8 channels (<= MaxChannels)
 *   - 44.1 / 48 / 96 / 192 kHz
 *   - PCM 16, 24 (packed), 32 (valid 24 or 32) bits; float 32 bits
 *   - consistent nBlockAlign / nAvgBytesPerSec
 */
BOOLEAN FtIsFormatSupported(_In_ PKSDATAFORMAT DataFormat,
                            _In_ ULONG FormatBufferSize,
                            _In_ ULONG MaxChannels);

/*
 * IMiniport::DataRangeIntersection implementation for the streaming pin.
 * Returns STATUS_NOT_IMPLEMENTED for ranges it does not own (PortCls then uses
 * its default handler), STATUS_NO_MATCH, STATUS_BUFFER_OVERFLOW (size query),
 * STATUS_BUFFER_TOO_SMALL or STATUS_SUCCESS.
 */
NTSTATUS FtWaveDataRangeIntersection(_In_ PKSDATARANGE ClientDataRange,
                                     _In_ PKSDATARANGE MyDataRange,
                                     _In_ ULONG OutputBufferLength,
                                     _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                         PVOID ResultantFormat,
                                     _Out_ PULONG ResultantFormatLength,
                                     _In_ ULONG MaxChannels);

/* Fills KSPROPERTY_DESCRIPTION (or a ULONG of access flags) for BASICSUPPORT. */
NTSTATUS FtPropertyHandlerBasicSupport(_In_ PPCPROPERTY_REQUEST PropertyRequest,
                                       _In_ ULONG AccessFlags);

/* Converts a QPC tick delta into whole frames without 64-bit overflow. */
ULONGLONG FtTicksToFrames(_In_ ULONGLONG Ticks, _In_ ULONGLONG Frequency, _In_ ULONG SampleRate);
