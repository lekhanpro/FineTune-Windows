// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Settings > Audio > Alert Volume (spec §4 "Windows System Sounds & Alert Volume"):
// the System Sounds audio session (IAudioSessionControl2::IsSystemSoundsSession() == S_OK)
// on the default (eConsole) render endpoint, via ISimpleAudioVolume. Windows routes system sounds to
// the default endpoint; FineTune follows that (no fake per-device control). External
// changes are reported by AudioSessionMonitor as an isSystemSounds session event.
#pragma once
#include "../src/Common.h"

namespace ft {
namespace wasapi {

class DeviceEnumerator;

class SystemSoundsSession {
public:
    explicit SystemSoundsSession(DeviceEnumerator& devices) : devices_(devices) {}

    HRESULT getVolume(float* volume01);
    HRESULT setVolume(float volume01, const GUID* eventContext);

private:
    HRESULT find(ComPtr<ISimpleAudioVolume>& out);

    DeviceEnumerator& devices_;
};

}  // namespace wasapi
}  // namespace ft
