#pragma once
#include <windows.h>
#include <stddef.h>

/////////////////////////////////////////////////////////////////////////////
// RTSSSharedMemoryV2 lives in the session namespace: while RTSS is not running, any process of the
// session can create it, and CapFrameX runs elevated. So the array offsets, entry sizes and counts of
// the header are read once and an entry is used only when it lies inside the committed part of the
// view. Before 2026-12-16 every walk trusted them and wrote the OSD text wherever they pointed.
/////////////////////////////////////////////////////////////////////////////
#define RTSS_FIELD_END(type, field) (offsetof(type, field) + sizeof(((type*)nullptr)->field))

namespace RTSSSharedMemoryView
{
	// The committed bytes from the start of the view, 0 when they cannot be queried.
	inline SIZE_T Size(LPCVOID view)
	{
		SIZE_T size = 0;
		MEMORY_BASIC_INFORMATION info = {};

		while (view && VirtualQuery(static_cast<const BYTE*>(view) + size, &info, sizeof(info)) == sizeof(info)
			&& info.AllocationBase == view && info.State == MEM_COMMIT && info.RegionSize > 0)
			size += info.RegionSize;

		return size;
	}

	struct Array
	{
		DWORD offset;
		DWORD count;
		DWORD stride;
		SIZE_T used;

		Array(DWORD arrayOffset, DWORD entryCount, DWORD entrySize, SIZE_T bytesUsed)
			: offset(arrayOffset), count(entryCount), stride(entrySize), used(bytesUsed)
		{
		}

		// The entry, or nullptr when its stride does not hold the bytes used or it leaves the view.
		template <typename T>
		T* Entry(LPVOID view, SIZE_T viewSize, DWORD index) const
		{
			if (stride < used)
				return nullptr;

			const ULONGLONG start = static_cast<ULONGLONG>(offset) + static_cast<ULONGLONG>(index) * stride;
			if (start + stride > viewSize)
				return nullptr;

			return reinterpret_cast<T*>(static_cast<BYTE*>(view) + start);
		}
	};
}
