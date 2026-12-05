// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - minwavertstream.cpp
 *
 * Null render stream. Nothing ever reads the cyclic buffer; the position is a
 * pure function of elapsed QPC time while in KSSTATE_RUN:
 *
 *   linearBytes = baseBytes + frames(now - runStart) * blockAlign
 *   PlayOffset  = linearBytes % bufferSize
 *
 * Event-driven clients get their notification event signalled from a
 * high-resolution EX_TIMER (callback at DISPATCH_LEVEL) every
 * bufferDuration / NotificationCount.
 *
 * IRQL notes: everything that takes m_PositionLock lives in non-paged code.
 * Only Init(), the destructor and QueryInterface are pageable.
 */
#include "definitions.h"
#include "endpoints.h"
#include "kshelper.h"
#include "minwavert.h"
#include "minwavertstream.h"

/* EX_TIMER callback (DISPATCH_LEVEL). */
static EXT_CALLBACK FtStreamNotificationTimer;

_Use_decl_annotations_
static VOID FtStreamNotificationTimer(PEX_TIMER Timer, PVOID Context)
{
    UNREFERENCED_PARAMETER(Timer);

    CMiniportWaveRTStream* stream = static_cast<CMiniportWaveRTStream*>(Context);
    if (stream != NULL)
    {
        stream->OnNotificationTimer();
    }
}

CMiniportWaveRTStream::CMiniportWaveRTStream(_In_opt_ PUNKNOWN UnknownOuter)
    : CUnknown(UnknownOuter),
      m_pMiniport(NULL),
      m_pPortStream(NULL),
      m_pNotificationTimer(NULL),
      m_KsState(KSSTATE_STOP),
      m_ulSampleRate(0),
      m_ulBlockAlign(0),
      m_ulBufferSize(0),
      m_pBufferMdl(NULL),
      m_ulNotificationsPerBuffer(0),
      m_llNotificationPeriodHns(0),
      m_pNotificationEvent(NULL),
      m_bTimerArmed(FALSE),
      m_ullQpcFrequency(0),
      m_llRunStartQpc(0),
      m_ullLinearBaseBytes(0)
{
    KeInitializeSpinLock(&m_PositionLock);
}

#pragma code_seg("PAGE")

CMiniportWaveRTStream::~CMiniportWaveRTStream()
{
    PAGED_CODE();

    if (m_pNotificationTimer != NULL)
    {
        /* Cancel + wait for an in-flight callback before the object goes away. */
        ExDeleteTimer(m_pNotificationTimer, TRUE, TRUE, NULL);
        m_pNotificationTimer = NULL;
    }

    if (m_pBufferMdl != NULL && m_pPortStream != NULL)
    {
        m_pPortStream->FreePagesFromMdl(m_pBufferMdl);
        m_pBufferMdl = NULL;
    }

    if (m_pPortStream != NULL)
    {
        m_pPortStream->Release();
        m_pPortStream = NULL;
    }

    if (m_pMiniport != NULL)
    {
        m_pMiniport->ReleaseStreamSlot();
        m_pMiniport->Release();
        m_pMiniport = NULL;
    }

    FT_LOG("FineTuneSink: stream destroyed\n");
}

STDMETHODIMP_(NTSTATUS)
CMiniportWaveRTStream::NonDelegatingQueryInterface(_In_ REFIID Interface, _COM_Outptr_ PVOID* Object)
{
    PAGED_CODE();

    if (Object == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    if (IsEqualGUID(Interface, IID_IUnknown))
    {
        *Object = PVOID(PUNKNOWN(static_cast<IMiniportWaveRTStreamNotification*>(this)));
    }
    else if (IsEqualGUID(Interface, IID_IMiniportWaveRTStream))
    {
        *Object = PVOID(static_cast<IMiniportWaveRTStream*>(this));
    }
    else if (IsEqualGUID(Interface, IID_IMiniportWaveRTStreamNotification))
    {
        *Object = PVOID(static_cast<IMiniportWaveRTStreamNotification*>(this));
    }
    else
    {
        *Object = NULL;
        return STATUS_INVALID_PARAMETER;
    }

    PUNKNOWN(*Object)->AddRef();
    return STATUS_SUCCESS;
}

NTSTATUS CMiniportWaveRTStream::Init(_In_ CMiniportWaveRT* Miniport,
                                     _In_ PPORTWAVERTSTREAM PortStream,
                                     _In_ PKSDATAFORMAT DataFormat)
{
    PAGED_CODE();

    if (Miniport == NULL || PortStream == NULL || DataFormat == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    PWAVEFORMATEX wfx = FtGetWaveFormatEx(DataFormat, DataFormat->FormatSize);
    if (wfx == NULL || wfx->nSamplesPerSec == 0 || wfx->nBlockAlign == 0)
    {
        return STATUS_INVALID_PARAMETER;
    }

    m_ulSampleRate = wfx->nSamplesPerSec;
    m_ulBlockAlign = wfx->nBlockAlign;

    LARGE_INTEGER frequency;
    (void)KeQueryPerformanceCounter(&frequency);
    m_ullQpcFrequency = static_cast<ULONGLONG>(frequency.QuadPart);
    if (m_ullQpcFrequency == 0)
    {
        return STATUS_INVALID_DEVICE_STATE;
    }

    m_pNotificationTimer = ExAllocateTimer(FtStreamNotificationTimer, this, EX_TIMER_HIGH_RESOLUTION);
    if (m_pNotificationTimer == NULL)
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    m_pPortStream = PortStream;
    m_pPortStream->AddRef();

    /* Set last: a non-NULL m_pMiniport means "this stream owns a stream slot". */
    m_pMiniport = Miniport;
    m_pMiniport->AddRef();

    FT_LOG("FineTuneSink: stream created %lu Hz, block %lu\n", m_ulSampleRate, m_ulBlockAlign);
    return STATUS_SUCCESS;
}

#pragma code_seg()

/* ---------------------------------------------------------------------------
 * Position
 * ------------------------------------------------------------------------- */

ULONGLONG CMiniportWaveRTStream::LinearPositionLocked(_In_ LONGLONG NowQpc) const
{
    ULONGLONG linear = m_ullLinearBaseBytes;
    if (m_KsState == KSSTATE_RUN && NowQpc > m_llRunStartQpc)
    {
        const ULONGLONG elapsed = static_cast<ULONGLONG>(NowQpc - m_llRunStartQpc);
        const ULONGLONG frames  = FtTicksToFrames(elapsed, m_ullQpcFrequency, m_ulSampleRate);
        linear += frames * m_ulBlockAlign;
    }
    return linear;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::GetPosition(_Out_ PKSAUDIO_POSITION Position)
{
    if (Position == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    const LARGE_INTEGER now = KeQueryPerformanceCounter(NULL);
    KIRQL oldIrql;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    const ULONGLONG linear = LinearPositionLocked(now.QuadPart);
    const ULONGLONG offset = (m_ulBufferSize != 0) ? (linear % m_ulBufferSize) : 0;
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    /* Render: the "hardware" consumes exactly at the play cursor. */
    Position->PlayOffset  = offset;
    Position->WriteOffset = offset;
    return STATUS_SUCCESS;
}

/* ---------------------------------------------------------------------------
 * State
 * ------------------------------------------------------------------------- */

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::SetState(_In_ KSSTATE State)
{
    BOOLEAN arm = FALSE;
    BOOLEAN disarm = FALSE;
    KIRQL   oldIrql;

    const LARGE_INTEGER now = KeQueryPerformanceCounter(NULL);

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);

    switch (State)
    {
    case KSSTATE_STOP:
        /* WaveRT semantics: position resets to zero on STOP. */
        m_ullLinearBaseBytes = 0;
        m_llRunStartQpc = 0;
        disarm = TRUE;
        break;

    case KSSTATE_ACQUIRE:
    case KSSTATE_PAUSE:
        if (m_KsState == KSSTATE_RUN)
        {
            /* Freeze the position where it is. */
            m_ullLinearBaseBytes = LinearPositionLocked(now.QuadPart);
            disarm = TRUE;
        }
        break;

    case KSSTATE_RUN:
        if (m_KsState != KSSTATE_RUN)
        {
            m_llRunStartQpc = now.QuadPart;
            arm = TRUE;
        }
        break;

    default:
        KeReleaseSpinLock(&m_PositionLock, oldIrql);
        return STATUS_INVALID_PARAMETER;
    }

    m_KsState = State;
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    if (disarm)
    {
        DisarmTimer();
    }
    if (arm)
    {
        ArmTimer();
    }

    FT_LOG("FineTuneSink: stream state -> %d\n", static_cast<int>(State));
    return STATUS_SUCCESS;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::SetFormat(_In_ PKSDATAFORMAT DataFormat)
{
    UNREFERENCED_PARAMETER(DataFormat);
    /* WaveRT streams are created with a fixed format; the engine re-creates the
       stream to change it. */
    return STATUS_NOT_SUPPORTED;
}

/* ---------------------------------------------------------------------------
 * Notification timer
 * ------------------------------------------------------------------------- */

VOID CMiniportWaveRTStream::ArmTimer()
{
    KIRQL    oldIrql;
    LONGLONG period;
    BOOLEAN  shouldArm;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    period = m_llNotificationPeriodHns;
    shouldArm = (m_pNotificationTimer != NULL &&
                 m_ulNotificationsPerBuffer != 0 &&
                 period > 0 &&
                 !m_bTimerArmed) ? TRUE : FALSE;
    if (shouldArm)
    {
        m_bTimerArmed = TRUE;
    }
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    if (shouldArm)
    {
        /* Negative due time = relative. Periodic with the same interval. */
        (void)ExSetTimer(m_pNotificationTimer, -period, period, NULL);
    }
}

VOID CMiniportWaveRTStream::DisarmTimer()
{
    KIRQL   oldIrql;
    BOOLEAN wasArmed;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    wasArmed = m_bTimerArmed;
    m_bTimerArmed = FALSE;
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    if (wasArmed && m_pNotificationTimer != NULL)
    {
        (void)ExCancelTimer(m_pNotificationTimer, NULL);
    }
}

VOID CMiniportWaveRTStream::OnNotificationTimer()
{
    KIRQL oldIrql;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    if (m_KsState == KSSTATE_RUN && m_pNotificationEvent != NULL)
    {
        (void)KeSetEvent(m_pNotificationEvent, 0, FALSE);
    }
    KeReleaseSpinLock(&m_PositionLock, oldIrql);
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::RegisterNotificationEvent(_In_ PKEVENT NotificationEvent)
{
    if (NotificationEvent == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }

    NTSTATUS ntStatus = STATUS_SUCCESS;
    KIRQL    oldIrql;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    if (m_pNotificationEvent != NULL && m_pNotificationEvent != NotificationEvent)
    {
        /* One event per stream (the audio engine only ever registers one). */
        ntStatus = STATUS_DEVICE_BUSY;
    }
    else
    {
        m_pNotificationEvent = NotificationEvent;
    }
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    return ntStatus;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::UnregisterNotificationEvent(_In_ PKEVENT NotificationEvent)
{
    NTSTATUS ntStatus = STATUS_INVALID_PARAMETER;
    KIRQL    oldIrql;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    if (NotificationEvent != NULL && m_pNotificationEvent == NotificationEvent)
    {
        m_pNotificationEvent = NULL;
        ntStatus = STATUS_SUCCESS;
    }
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    return ntStatus;
}

/* ---------------------------------------------------------------------------
 * Buffer management
 * ------------------------------------------------------------------------- */

NTSTATUS CMiniportWaveRTStream::AllocateBufferInternal(_In_ ULONG NotificationCount,
                                                       _In_ ULONG RequestedSize,
                                                       _Out_ PMDL* AudioBufferMdl,
                                                       _Out_ ULONG* ActualSize,
                                                       _Out_ ULONG* OffsetFromFirstPage,
                                                       _Out_ MEMORY_CACHING_TYPE* CacheType)
{
    if (AudioBufferMdl == NULL || ActualSize == NULL || OffsetFromFirstPage == NULL || CacheType == NULL)
    {
        return STATUS_INVALID_PARAMETER;
    }
    *AudioBufferMdl = NULL;
    *ActualSize = 0;
    *OffsetFromFirstPage = 0;
    *CacheType = MmCached;

    if (m_pPortStream == NULL || m_ulBlockAlign == 0 || RequestedSize < m_ulBlockAlign)
    {
        return STATUS_INVALID_PARAMETER;
    }

    const ULONG size   = RequestedSize - (RequestedSize % m_ulBlockAlign);
    const ULONG frames = size / m_ulBlockAlign;
    if (NotificationCount != 0 && frames < NotificationCount)
    {
        return STATUS_INVALID_PARAMETER;
    }

    /* Drop any previous allocation first (re-allocation after a format/period change). */
    FreeBufferInternal(NULL);

    PHYSICAL_ADDRESS highAddress;
    highAddress.HighPart = 0;
    highAddress.LowPart  = MAXULONG;

    PMDL mdl = m_pPortStream->AllocatePagesForMdl(highAddress, size);
    if (mdl == NULL)
    {
        return STATUS_INSUFFICIENT_RESOURCES;
    }
    if (MmGetMdlByteCount(mdl) < size)
    {
        /* Partial allocation: not usable as a cyclic buffer. */
        m_pPortStream->FreePagesFromMdl(mdl);
        return STATUS_INSUFFICIENT_RESOURCES;
    }

    LONGLONG period = 0;
    if (NotificationCount != 0)
    {
        const ULONGLONG durationHns = (static_cast<ULONGLONG>(frames) * FT_HNS_PER_SECOND) / m_ulSampleRate;
        period = static_cast<LONGLONG>(durationHns / NotificationCount);
        if (period < FT_MIN_NOTIFICATION_PERIOD_HNS)
        {
            period = FT_MIN_NOTIFICATION_PERIOD_HNS;
        }
    }

    KIRQL oldIrql;
    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    m_pBufferMdl               = mdl;
    m_ulBufferSize             = size;
    m_ulNotificationsPerBuffer = NotificationCount;
    m_llNotificationPeriodHns  = period;
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    *AudioBufferMdl      = mdl;
    *ActualSize          = size;
    *OffsetFromFirstPage = 0;
    *CacheType           = MmCached;

    FT_LOG("FineTuneSink: buffer %lu bytes, %lu notifications, period %I64d hns\n",
           size, NotificationCount, period);
    return STATUS_SUCCESS;
}

VOID CMiniportWaveRTStream::FreeBufferInternal(_In_opt_ PMDL AudioBufferMdl)
{
    PMDL  toFree = NULL;
    KIRQL oldIrql;

    KeAcquireSpinLock(&m_PositionLock, &oldIrql);
    if (m_pBufferMdl != NULL && (AudioBufferMdl == NULL || AudioBufferMdl == m_pBufferMdl))
    {
        toFree                     = m_pBufferMdl;
        m_pBufferMdl               = NULL;
        m_ulBufferSize             = 0;
        m_ulNotificationsPerBuffer = 0;
        m_llNotificationPeriodHns  = 0;
    }
    KeReleaseSpinLock(&m_PositionLock, oldIrql);

    if (toFree != NULL && m_pPortStream != NULL)
    {
        m_pPortStream->FreePagesFromMdl(toFree);
    }
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::AllocateAudioBuffer(_In_ ULONG RequestedSize,
                                                                   _Out_ PMDL* AudioBufferMdl,
                                                                   _Out_ ULONG* ActualSize,
                                                                   _Out_ ULONG* OffsetFromFirstPage,
                                                                   _Out_ MEMORY_CACHING_TYPE* CacheType)
{
    return AllocateBufferInternal(0, RequestedSize, AudioBufferMdl, ActualSize, OffsetFromFirstPage, CacheType);
}

STDMETHODIMP_(NTSTATUS)
CMiniportWaveRTStream::AllocateBufferWithNotification(_In_ ULONG NotificationCount,
                                                      _In_ ULONG RequestedSize,
                                                      _Out_ PMDL* AudioBufferMdl,
                                                      _Out_ ULONG* ActualSize,
                                                      _Out_ ULONG* OffsetFromFirstPage,
                                                      _Out_ MEMORY_CACHING_TYPE* CacheType)
{
    if (NotificationCount == 0)
    {
        return STATUS_INVALID_PARAMETER;
    }
    return AllocateBufferInternal(NotificationCount, RequestedSize, AudioBufferMdl, ActualSize,
                                  OffsetFromFirstPage, CacheType);
}

STDMETHODIMP_(VOID) CMiniportWaveRTStream::FreeAudioBuffer(_In_opt_ PMDL AudioBufferMdl, _In_ ULONG BufferSize)
{
    UNREFERENCED_PARAMETER(BufferSize);
    FreeBufferInternal(AudioBufferMdl);
}

STDMETHODIMP_(VOID) CMiniportWaveRTStream::FreeBufferWithNotification(_In_ PMDL AudioBufferMdl, _In_ ULONG BufferSize)
{
    UNREFERENCED_PARAMETER(BufferSize);
    FreeBufferInternal(AudioBufferMdl);
}

/* ---------------------------------------------------------------------------
 * Hardware registers / latency: none (virtual device).
 * ------------------------------------------------------------------------- */

STDMETHODIMP_(VOID) CMiniportWaveRTStream::GetHWLatency(_Out_ KSRTAUDIO_HWLATENCY* hwLatency)
{
    if (hwLatency != NULL)
    {
        hwLatency->FifoSize     = 0;
        hwLatency->ChipsetDelay = 0;
        hwLatency->CodecDelay   = 0;
    }
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::GetPositionRegister(_Out_ KSRTAUDIO_HWREGISTER* Register)
{
    UNREFERENCED_PARAMETER(Register);
    return STATUS_NOT_SUPPORTED;
}

STDMETHODIMP_(NTSTATUS) CMiniportWaveRTStream::GetClockRegister(_Out_ KSRTAUDIO_HWREGISTER* Register)
{
    UNREFERENCED_PARAMETER(Register);
    return STATUS_NOT_SUPPORTED;
}
