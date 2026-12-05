// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Single include point for the Windows SDK headers used by the engine (MSVC Windows SDK
// and mingw-w64 / llvm-mingw). Declarations that are missing from one of the SDKs are
// NOT taken from SDK headers at all: the engine defines layout-identical private
// equivalents (see tap/ProcessLoopbackTap.h, wasapi/PolicyConfig.h,
// wasapi/AudioPolicyConfig.h, ddc/DdcController.cpp) so both toolchains see one code path.
#pragma once

#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif

#include <windows.h>
#include <objbase.h>
#include <mmreg.h>
#include <ks.h>
#include <ksmedia.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <audiopolicy.h>
#include <endpointvolume.h>
#include <devicetopology.h>
#include <propsys.h>
#include <tlhelp32.h>

// mingw-w64's endpointvolume.h only forward-declares IAudioMeterInformation (the MSVC
// Windows SDK defines it). Layout per the Windows SDK; used only on the mingw syntax-check
// toolchain.
#if defined(__MINGW32__) && !defined(__IAudioMeterInformation_INTERFACE_DEFINED__)
#define __IAudioMeterInformation_INTERFACE_DEFINED__
interface IAudioMeterInformation : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetPeakValue(float* pfPeak) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetMeteringChannelCount(UINT* pnChannelCount) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetChannelsPeakValues(UINT32 u32ChannelCount, float* afPeakValues) = 0;
    virtual HRESULT STDMETHODCALLTYPE QueryHardwareSupport(DWORD* pdwHardwareSupportMask) = 0;
};
#endif
