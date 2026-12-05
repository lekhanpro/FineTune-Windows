// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
/*
 * FineTune Audio Sink - NewDelete.h
 *
 * Kernel-mode global new/delete. There is no CRT in kernel mode, so every
 * allocation goes through the tagged placement form:
 *     new (POOL_FLAG_NON_PAGED, FT_POOLTAG) CFoo(...)
 * The placement operator is noexcept so the compiler null-checks the result
 * before running the constructor.
 */
#pragma once

_When_(return != NULL, _Post_writable_byte_size_(Size))
PVOID __cdecl operator new(size_t Size, POOL_FLAGS PoolFlags, ULONG Tag) noexcept;

/* Matching placement delete (only invoked if a constructor throws, which
   cannot happen in kernel mode; required to silence C4291). */
void __cdecl operator delete(PVOID Pointer, POOL_FLAGS PoolFlags, ULONG Tag);

void __cdecl operator delete(_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer);
void __cdecl operator delete(_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer, _In_ size_t Size);
void __cdecl operator delete[](_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer);
void __cdecl operator delete[](_Pre_maybenull_ __drv_freesMem(Mem) PVOID Pointer, _In_ size_t Size);
