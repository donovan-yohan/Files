// Copyright (c) Files Community
// Licensed under the MIT License.

#include <windows.h>
#include <shlobj.h>
#include <wil/resource.h>
#include <algorithm>
#include <cstring>
#include <cwchar>
#include <string_view>

namespace
{
	enum Result : DWORD { Success = 0, Invalid = 2, Superseded = 3, Busy = 4, Failed = 5, Timeout = 6 };
	struct Request
	{
		DWORD magic;
		DWORD sequence;
		DWORD effect;
		DWORD bytes;
	};
	static_assert(sizeof(Request) == 16 && sizeof(wchar_t) == 2);
	constexpr UINT MaxSimpleItems = 128;
	using Global = wil::unique_any<HGLOBAL, decltype(&::GlobalFree), ::GlobalFree>;

	bool ReadExact(HANDLE input, void* destination, DWORD bytes)
	{
		auto cursor = static_cast<BYTE*>(destination);
		while (bytes)
		{
			DWORD read;
			if (!ReadFile(input, cursor, bytes, &read, nullptr) || !read)
				return false;
			cursor += read;
			bytes -= read;
		}
		return true;
	}

	bool IsAbsolutePath(std::wstring_view path)
	{
		if (path.size() >= 32768 || path.starts_with(L"\\\\.\\") ||
			std::any_of(path.begin(), path.end(), [](wchar_t ch) { return ch < L' '; }))
			return false;

		if (path.starts_with(L"\\\\?\\UNC\\"))
			path.remove_prefix(8);
		else if (path.starts_with(L"\\\\") && !path.starts_with(L"\\\\?\\"))
			path.remove_prefix(2);
		else
		{
			if (path.starts_with(L"\\\\?\\"))
				path.remove_prefix(4);
			if (path.size() < 3 || path[1] != L':' || path[2] != L'\\' ||
				!((path[0] >= L'A' && path[0] <= L'Z') || (path[0] >= L'a' && path[0] <= L'z')))
				return false;
			return path.find_first_of(L"/:*?\"<>|", 3) == path.npos;
		}

		const auto share = path.find(L'\\');
		return share != path.npos && share > 0 && share + 1 < path.size() && path[share + 1] != L'\\' &&
			path.find_first_of(L"/:*?\"<>|") == path.npos;
	}

	// Only use simple PIDLs. Resolving names through the Shell can visit a share or hydrate files.
	Global MakeIdList(const wchar_t* paths, UINT count)
	{
		using SimplePidl = PIDLIST_ABSOLUTE (WINAPI*)(PCWSTR);
		auto makePidl = reinterpret_cast<SimplePidl>(GetProcAddress(GetModuleHandleW(L"shell32.dll"), "SHSimpleIDListFromPath"));
		if (!makePidl || FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED)))
			return {};
		auto cleanup = wil::scope_exit([] { CoUninitialize(); });

		PIDLIST_ABSOLUTE items[MaxSimpleItems]{};
		auto freeItems = wil::scope_exit([&] {
			for (auto item : items)
				CoTaskMemFree(item);
		});
		const auto start = GetTickCount64();
		UINT size = (count + 2) * sizeof(UINT) + sizeof(USHORT);
		for (UINT i = 0; i < count; ++i)
		{
			items[i] = makePidl(paths);
			if (!items[i] || GetTickCount64() - start > 50)
				return {};
			size += ILGetSize(items[i]);
			paths += std::wcslen(paths) + 1;
		}

		Global data(GlobalAlloc(GHND, size));
		auto list = data ? static_cast<CIDA*>(GlobalLock(data.get())) : nullptr;
		if (!list)
			return {};
		list->cidl = count;
		list->aoffset[0] = (count + 2) * sizeof(UINT); // Empty desktop PIDL followed by absolute children.
		UINT offset = list->aoffset[0] + sizeof(USHORT);
		for (UINT i = 0; i < count; ++i)
		{
			list->aoffset[i + 1] = offset;
			const UINT length = ILGetSize(items[i]);
			std::memcpy(reinterpret_cast<BYTE*>(list) + offset, items[i], length);
			offset += length;
		}
		GlobalUnlock(data.get());
		return data;
	}

	bool Publish(UINT format, Global& data)
	{
		if (!SetClipboardData(format, data.get()))
			return false;
		data.release();
		return true;
	}

	DWORD WINAPI WriteClipboard(void*)
	{
		HANDLE input = GetStdHandle(STD_INPUT_HANDLE);
		Request request{};
		if (GetFileType(input) != FILE_TYPE_PIPE || !ReadExact(input, &request, sizeof(request)) ||
			request.magic != 0x31424346 || request.bytes < 4 || request.bytes > 16 * 1024 * 1024 || request.bytes % 2 ||
			(request.effect != DROPEFFECT_COPY && request.effect != DROPEFFECT_MOVE && request.effect != (DROPEFFECT_COPY | DROPEFFECT_LINK)))
			return Invalid;

		Global drop(GlobalAlloc(GHND, sizeof(DROPFILES) + request.bytes));
		Global ids;
		{
			auto header = drop ? static_cast<DROPFILES*>(GlobalLock(drop.get())) : nullptr;
			if (!header)
				return Failed;
			auto unlock = wil::scope_exit([&] { GlobalUnlock(drop.get()); });
			header->pFiles = sizeof(DROPFILES);
			header->fWide = TRUE;
			auto paths = reinterpret_cast<wchar_t*>(header + 1);
			const int length = static_cast<int>(request.bytes / sizeof(wchar_t));
			if (!ReadExact(input, paths, request.bytes) || paths[length - 1] || paths[length - 2] ||
				!WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, paths, length, nullptr, 0, nullptr, nullptr))
				return Invalid;

			UINT count = 0;
			bool simple = true;
			for (auto path = paths; path < paths + length - 1; )
			{
				std::wstring_view name(path);
				if (!IsAbsolutePath(name))
					return Invalid;
				++count;
				simple = simple && name[0] != L'\\' && name.size() < MAX_PATH;
				path += name.size() + 1;
			}
			if (simple && count <= MaxSimpleItems)
				ids = MakeIdList(paths, count);
		}

		const UINT preferred = RegisterClipboardFormatW(CFSTR_PREFERREDDROPEFFECT);
		const UINT shell = ids ? RegisterClipboardFormatW(CFSTR_SHELLIDLIST) : 0;
		Global effect(GlobalAlloc(GHND, sizeof(DWORD)));
		auto value = effect ? static_cast<DWORD*>(GlobalLock(effect.get())) : nullptr;
		if (!value)
			return Failed;
		*value = request.effect;
		GlobalUnlock(effect.get());
		if (!preferred)
			return Failed;

		HWND owner = CreateWindowExW(0, L"STATIC", nullptr, 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, GetModuleHandleW(nullptr), nullptr);
		if (!owner)
			return Failed;
		auto destroy = wil::scope_exit([&] { DestroyWindow(owner); });
		for (int attempt = 0; !OpenClipboard(owner); ++attempt)
		{
			if (attempt == 19)
				return Busy;
			Sleep(25);
		}

		Result result = Superseded;
		// Zero can mean a fresh window station or lack of access. Require the lock,
		// the exact original sequence and an empty, unowned clipboard for that case.
		if (GetClipboardSequenceNumber() == request.sequence &&
			(request.sequence != 0 || (!GetClipboardOwner() && CountClipboardFormats() == 0)))
		{
			// Transfer the effect first so an interrupted cut cannot become a plain copy.
			result = Failed;
			if (EmptyClipboard() && Publish(preferred, effect) && Publish(CF_HDROP, drop))
			{
				if (shell)
					Publish(shell, ids);
				result = Success;
			}
		}
		// A successor may advance only across our own commit, never a later peer's write.
		const DWORD committed = GetClipboardSequenceNumber();
		if (!CloseClipboard())
			return Failed;
		if (result == Success)
		{
			const DWORD receipt[] = { request.magic, committed };
			DWORD written{};
			if (!WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), receipt, sizeof(receipt), &written, nullptr) || written != sizeof(receipt))
				return Failed;
		}
		return result;
	}
}

int RunClipboardWriter()
{
	// The entry thread stays outside both the stdin read and synchronous clipboard owner messages.
	const auto start = GetTickCount64();
	wil::unique_handle writer(CreateThread(nullptr, 0, WriteClipboard, nullptr, 0, nullptr));
	if (!writer)
		return Failed;
	const auto elapsed = GetTickCount64() - start;
	if (elapsed >= 3000 || WaitForSingleObject(writer.get(), 3000 - static_cast<DWORD>(elapsed)) != WAIT_OBJECT_0)
	{
		TerminateProcess(GetCurrentProcess(), Timeout);
		return Timeout;
	}
	DWORD result;
	return GetExitCodeThread(writer.get(), &result) ? static_cast<int>(result) : Failed;
}
