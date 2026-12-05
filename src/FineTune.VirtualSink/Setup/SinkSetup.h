// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTuneSinkSetup - device / driver-package management for the
 * FineTune Audio Sink (ROOT\FineTuneVirtualSink).
 */
#pragma once

#include <windows.h>
#include <string>
#include <vector>

namespace ftsetup
{
    /* Identity constants - keep in sync with Driver/FineTuneVirtualSink.inf and SinkDetection.md. */
    extern const wchar_t kHardwareId[];        /* L"ROOT\FineTuneVirtualSink"            */
    extern const wchar_t kRootDeviceName[];    /* L"FineTuneVirtualSink" -> ROOT\FINETUNEVIRTUALSINK\nnnn */
    extern const wchar_t kInfFileName[];       /* L"FineTuneVirtualSink.inf"              */
    extern const wchar_t kCatalogFileName[];   /* L"FineTuneVirtualSink.cat"              */
    extern const wchar_t kEndpointNameToken[]; /* L"FineTune Audio Sink"                  */
    extern const wchar_t kInstanceIdToken[];   /* L"ROOT\FINETUNEVIRTUALSINK"            */

    struct SinkDevice
    {
        std::wstring instanceId;     /* e.g. ROOT\FINETUNEVIRTUALSINK\0000 */
        std::wstring driverInf;      /* published name, e.g. oem42.inf (empty if no driver) */
        bool         present = false;
        bool         started = false;
        ULONG        problemCode = 0;
    };

    struct SinkEndpoint
    {
        std::wstring endpointId;     /* IMMDevice::GetId */
        std::wstring friendlyName;   /* PKEY_Device_FriendlyName */
    };

    struct OperationResult
    {
        int          exitCode = 0;   /* FtSetupExitCode */
        DWORD        win32Error = ERROR_SUCCESS;
        bool         rebootRequired = false;
        std::wstring message;
    };

    bool IsProcessElevated();
    bool IsWow64();

    /* Root-enumerated devnodes whose hardware ID list contains kHardwareId. */
    std::vector<SinkDevice> FindSinkDevices(DWORD* win32Error);

    /* Driver packages in %WINDIR%\INF (oem*.inf) whose [Version] CatalogFile is ours. */
    std::vector<std::wstring> FindSinkDriverPackages();

    OperationResult Install(const std::wstring& infPath);
    OperationResult Uninstall();

    /* Endpoint probe (EndpointProbe.cpp). Implements SinkDetection.md exactly. */
    bool FindActiveSinkEndpoint(SinkEndpoint* endpoint);

    /* Case-insensitive (ordinal) substring test. */
    bool ContainsNoCase(const std::wstring& haystack, const wchar_t* needle);

    std::wstring FormatWin32Error(DWORD error);
    std::wstring FormatHex32(DWORD value);   /* "0x0000ABCD" */
}
