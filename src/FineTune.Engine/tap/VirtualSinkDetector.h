// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Identifies the FineTune Audio Sink endpoint. Rule (src/FineTune.VirtualSink/Setup/
// EndpointProbe.cpp, SinkDetection rules): an endpoint is the sink when
//   (a) PKEY_Device_FriendlyName contains "FineTune Audio Sink" (case-insensitive), OR
//   (b) the KS topology filter it is connected to belongs to the devnode
//       ROOT\FINETUNEVIRTUALSINK (case-insensitive; '#' separators normalized to '\').
// The sink is never shown to the user and never chosen as a destination.
#pragma once
#include <string>

#include "../src/Common.h"

namespace ft {
namespace tap {

class VirtualSinkDetector {
public:
    static constexpr const wchar_t* kEndpointNameToken = L"FineTune Audio Sink";
    static constexpr const wchar_t* kInstanceIdToken = L"ROOT\\FINETUNEVIRTUALSINK";

    /// Pure rule evaluation (unit-testable).
    static bool matches(const std::wstring& friendlyName, const std::wstring& ownerFilterId);
    /// Device-topology connected filter id of the endpoint's first connector ("" if none).
    static std::wstring ownerFilterId(IMMDevice* device);
    /// Evaluates the rule on a live endpoint.
    static bool isSink(IMMDevice* device);
    /// Endpoint id of the ACTIVE sink render endpoint, or "" when not installed/active.
    static std::wstring findActiveSink(IMMDeviceEnumerator* enumerator);
    /// Self-contained probe (creates its own enumerator on a temporary MTA thread).
    static bool probeInstalled();
};

}  // namespace tap
}  // namespace ft
