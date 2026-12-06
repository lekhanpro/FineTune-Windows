// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - NewDelete.cpp
 */
#include "definitions.h"

/* ExAllocatePool2 zero-initialises the allocation (Windows 10 2004+). */
_When_(return != NULL, _Post_writable_byte_size_(Size))
PVOID __cdecl operator new(size_t Size, POOL_FLAGS PoolFlags, ULONG Tag) noexcept
{
    if (Size == 0)
    {
        Size = 1;
    }
    return ExAllocatePool2(PoolFlags, Size, Tag);
}

void __cdecl operator delete(PVOID Pointer, POOL_FLAGS PoolFlags, ULONG Tag)
{
    UNREFERENCED_PARAMETER(PoolFlags);
    UNREFERENCED_PARAMETER(Tag);
    if (Pointer != NULL)
    {
        ExFreePool(Pointer);
    }
}

// The unsized operator delete(PVOID) comes from PortCls stdunk.lib (built with
// _NEW_DELETE_OPERATORS_); defining it here as well fails with LNK2005.

void __cdecl operator delete(_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer, _In_ size_t Size)
{
    UNREFERENCED_PARAMETER(Size);
    if (Pointer != NULL)
    {
        ExFreePool(Pointer);
    }
}

void __cdecl operator delete[](_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer)
{
    if (Pointer != NULL)
    {
        ExFreePool(Pointer);
    }
}

void __cdecl operator delete[](_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer, _In_ size_t Size)
{
    UNREFERENCED_PARAMETER(Size);
    if (Pointer != NULL)
    {
        ExFreePool(Pointer);
    }
}
