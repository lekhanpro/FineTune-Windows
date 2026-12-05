// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - minwavertstream.h
 *
 * CMiniportWaveRTStream: a render stream whose cyclic buffer is never read.
 * The play position advances in real time (KeQueryPerformanceCounter) so the
 * Windows audio engine keeps pumping, and an optional high-resolution timer
 * (DPC-level callback) signals the event-driven notification event once per
 * notification period.
 */
#pragma once

#include "endpoints.h"

class CMiniportWaveRT;

class CMiniportWaveRTStream : public IMiniportWaveRTStreamNotification, public CUnknown
{
public:
    DECLARE_STD_UNKNOWN();

    explicit CMiniportWaveRTStream(_In_opt_ PUNKNOWN UnknownOuter);
    ~CMiniportWaveRTStream();

    NTSTATUS Init(_In_ CMiniportWaveRT* Miniport,
                  _In_ PPORTWAVERTSTREAM PortStream,
                  _In_ PKSDATAFORMAT DataFormat);

    /* IMiniportWaveRTStream */
    STDMETHODIMP_(NTSTATUS) SetFormat(_In_ PKSDATAFORMAT DataFormat);
    STDMETHODIMP_(NTSTATUS) SetState(_In_ KSSTATE State);
    STDMETHODIMP_(NTSTATUS) GetPosition(_Out_ PKSAUDIO_POSITION Position);
    STDMETHODIMP_(NTSTATUS) AllocateAudioBuffer(_In_ ULONG RequestedSize,
                                                _Out_ PMDL* AudioBufferMdl,
                                                _Out_ ULONG* ActualSize,
                                                _Out_ ULONG* OffsetFromFirstPage,
                                                _Out_ MEMORY_CACHING_TYPE* CacheType);
    STDMETHODIMP_(VOID)     FreeAudioBuffer(_In_opt_ PMDL AudioBufferMdl, _In_ ULONG BufferSize);
    STDMETHODIMP_(VOID)     GetHWLatency(_Out_ KSRTAUDIO_HWLATENCY* hwLatency);
    STDMETHODIMP_(NTSTATUS) GetPositionRegister(_Out_ KSRTAUDIO_HWREGISTER* Register);
    STDMETHODIMP_(NTSTATUS) GetClockRegister(_Out_ KSRTAUDIO_HWREGISTER* Register);

    /* IMiniportWaveRTStreamNotification */
    STDMETHODIMP_(NTSTATUS) AllocateBufferWithNotification(_In_ ULONG NotificationCount,
                                                           _In_ ULONG RequestedSize,
                                                           _Out_ PMDL* AudioBufferMdl,
                                                           _Out_ ULONG* ActualSize,
                                                           _Out_ ULONG* OffsetFromFirstPage,
                                                           _Out_ MEMORY_CACHING_TYPE* CacheType);
    STDMETHODIMP_(VOID)     FreeBufferWithNotification(_In_ PMDL AudioBufferMdl, _In_ ULONG BufferSize);
    STDMETHODIMP_(NTSTATUS) RegisterNotificationEvent(_In_ PKEVENT NotificationEvent);
    STDMETHODIMP_(NTSTATUS) UnregisterNotificationEvent(_In_ PKEVENT NotificationEvent);

    /* Called from the EX_TIMER callback at DISPATCH_LEVEL. */
    VOID OnNotificationTimer();

private:
    NTSTATUS  AllocateBufferInternal(_In_ ULONG NotificationCount,
                                     _In_ ULONG RequestedSize,
                                     _Out_ PMDL* AudioBufferMdl,
                                     _Out_ ULONG* ActualSize,
                                     _Out_ ULONG* OffsetFromFirstPage,
                                     _Out_ MEMORY_CACHING_TYPE* CacheType);
    VOID      FreeBufferInternal(_In_opt_ PMDL AudioBufferMdl);
    ULONGLONG LinearPositionLocked(_In_ LONGLONG NowQpc) const;
    VOID      ArmTimer();
    VOID      DisarmTimer();

    CMiniportWaveRT*    m_pMiniport;
    PPORTWAVERTSTREAM   m_pPortStream;
    PEX_TIMER           m_pNotificationTimer;

    KSPIN_LOCK          m_PositionLock;         /* guards everything below */
    KSSTATE             m_KsState;
    ULONG               m_ulSampleRate;
    ULONG               m_ulBlockAlign;
    ULONG               m_ulBufferSize;         /* bytes, multiple of block align */
    PMDL                m_pBufferMdl;
    ULONG               m_ulNotificationsPerBuffer;
    LONGLONG            m_llNotificationPeriodHns;
    PKEVENT             m_pNotificationEvent;
    BOOLEAN             m_bTimerArmed;

    ULONGLONG           m_ullQpcFrequency;
    LONGLONG            m_llRunStartQpc;        /* QPC at the last transition to RUN */
    ULONGLONG           m_ullLinearBaseBytes;   /* bytes consumed before the current RUN segment */
};
