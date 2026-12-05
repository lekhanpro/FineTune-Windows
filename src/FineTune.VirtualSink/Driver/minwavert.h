// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - minwavert.h
 *
 * CMiniportWaveRT: WaveRT miniport for the render-only null endpoint.
 */
#pragma once

#include "endpoints.h"

class CMiniportWaveRTStream;

class CMiniportWaveRT : public IMiniportWaveRT, public CUnknown
{
public:
    DECLARE_STD_UNKNOWN();

    CMiniportWaveRT(_In_ PUNKNOWN UnknownAdapter, _In_ const ENDPOINT_MINIPAIR* MiniportPair);
    ~CMiniportWaveRT();

    /* IMiniport */
    STDMETHODIMP_(NTSTATUS) GetDescription(_Out_ PPCFILTER_DESCRIPTOR* Description);
    STDMETHODIMP_(NTSTATUS) DataRangeIntersection(_In_ ULONG PinId,
                                                  _In_ PKSDATARANGE DataRange,
                                                  _In_ PKSDATARANGE MatchingDataRange,
                                                  _In_ ULONG OutputBufferLength,
                                                  _Out_writes_bytes_to_opt_(OutputBufferLength, *ResultantFormatLength)
                                                      PVOID ResultantFormat,
                                                  _Out_ PULONG ResultantFormatLength);

    /* IMiniportWaveRT */
    STDMETHODIMP_(NTSTATUS) Init(_In_ PUNKNOWN UnknownAdapter,
                                 _In_ PRESOURCELIST ResourceList,
                                 _In_ PPORTWAVERT Port);
    STDMETHODIMP_(NTSTATUS) NewStream(_Out_ PMINIPORTWAVERTSTREAM* Stream,
                                      _In_ PPORTWAVERTSTREAM PortStream,
                                      _In_ ULONG Pin,
                                      _In_ BOOLEAN Capture,
                                      _In_ PKSDATAFORMAT DataFormat);
    STDMETHODIMP_(NTSTATUS) GetDeviceDescription(_Out_ PDEVICE_DESCRIPTION DeviceDescription);

    /* Helpers used by streams / property handlers. */
    NTSTATUS PropertyHandlerProposedFormat(_In_ PPCPROPERTY_REQUEST PropertyRequest);
    BOOLEAN  AcquireStreamSlot();
    VOID     ReleaseStreamSlot();
    ULONG    GetMaxChannels() const { return m_ulMaxChannels; }

private:
    PUNKNOWN             m_pAdapterCommon;
    PPORTWAVERT          m_pPort;
    PCFILTER_DESCRIPTOR* m_pFilterDescriptor;
    ULONG                m_ulMaxChannels;
    LONG                 m_lMaxStreams;
    volatile LONG        m_lActiveStreams;
};

/* Factory referenced from ENDPOINT_MINIPAIR. */
NTSTATUS CreateMiniportWaveRT(_Out_ PUNKNOWN* Unknown,
                              _In_ PUNKNOWN UnknownAdapter,
                              _In_ const ENDPOINT_MINIPAIR* MiniportPair);

/* Filter-level property handler (KSPROPSETID_Pin / PROPOSEDATAFORMAT). */
NTSTATUS PropertyHandler_WaveFilter(_In_ PPCPROPERTY_REQUEST PropertyRequest);
