// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - guids.cpp
 *
 * Instantiates every DEFINE_GUID used by this driver (PortCls CLSIDs/IIDs and
 * IID_IAdapterCommon) exactly once. DEFINE_GUID under INITGUID emits
 * __declspec(selectany) definitions, so this cannot clash with library copies.
 */
#include <initguid.h>
#include "definitions.h"
#include "common.h"
