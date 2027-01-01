// Copyright (c) Files Community
// Licensed under the MIT License.

#define NOMINMAX
#include <windows.h>
#include <shlobj.h>
#include <winrt/Windows.ApplicationModel.DataTransfer.h>
#include <winrt/Windows.Storage.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <filesystem>
#include <string>
#include <vector>

namespace fs = std::filesystem;
using namespace winrt::Windows::ApplicationModel::DataTransfer;
using Paths = std::vector<std::wstring>;
using Packet = std::vector<BYTE>;

enum class Mode { Normal, BlockOwner, StallInput };

#define CHECK(expr) do { if (!(expr)) { std::printf("FAIL line %d: %s\n", __LINE__, #expr); throw 1; } } while (false)

static std::wstring launcher, desktop;
static HWND owner;
static UINT preferredEffect;

static void checkName(HANDLE object, const std::wstring& expected)
{
	wchar_t name[128]{};
	DWORD size{};
	CHECK(GetUserObjectInformationW(object, UOI_NAME, name, sizeof(name), &size));
	CHECK(name == expected);
}

static void isolate(const std::wstring& station)
{
	SetLastError(ERROR_SUCCESS);
	auto ws = CreateWindowStationW(station.c_str(), 0, WINSTA_ALL_ACCESS, nullptr);
	CHECK(ws && GetLastError() != ERROR_ALREADY_EXISTS);
	CHECK(SetProcessWindowStation(ws));
	auto desk = CreateDesktopW(L"lab", nullptr, nullptr, 0, GENERIC_ALL, nullptr);
	CHECK(desk && SetThreadDesktop(desk));
	checkName(GetProcessWindowStation(), station);
	checkName(GetThreadDesktop(GetCurrentThreadId()), L"lab");
	desktop = station + L"\\lab";
}

static Packet request(DWORD sequence, DWORD effect, const Paths& paths)
{
	std::wstring body;
	for (const auto& path : paths)
	{
		body += path;
		body.push_back(L'\0');
	}
	body.push_back(L'\0');
	const DWORD size = static_cast<DWORD>(body.size() * sizeof(wchar_t));
	const DWORD header[] = { 0x31424346, sequence, effect, size };
	static_assert(sizeof(header) == 16 && sizeof(wchar_t) == 2);
	Packet bytes(sizeof(header) + size);
	std::memcpy(bytes.data(), header, sizeof(header));
	std::memcpy(bytes.data() + sizeof(header), body.data(), size);
	return bytes;
}

static void pump()
{
	MSG msg;
	for (int i = 0; i < 32 && PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE); ++i)
	{
		TranslateMessage(&msg);
		DispatchMessageW(&msg);
	}
}

static void run(const char* name, const Packet& input, DWORD expected, Mode mode = Mode::Normal)
{
	std::printf("%s ", name);
	// Queue the entire small fixture before launch. Only the stalled case withholds EOF.
	constexpr DWORD capacity = 65536;
	CHECK(input.size() <= capacity);
	SECURITY_ATTRIBUTES sa{ sizeof(sa), nullptr, TRUE };
	HANDLE readEnd, writeEnd;
	CHECK(CreatePipe(&readEnd, &writeEnd, &sa, capacity));
	winrt::handle reader{ readEnd }, writer{ writeEnd };
	CHECK(SetHandleInformation(writeEnd, HANDLE_FLAG_INHERIT, 0));
	DWORD written{};
	CHECK(WriteFile(writeEnd, input.data(), static_cast<DWORD>(input.size()), &written, nullptr));
	CHECK(written == input.size());
	if (mode != Mode::StallInput)
		writer.close();

	winrt::handle sink{ CreateFileW(L"NUL", GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, &sa, OPEN_EXISTING, 0, nullptr) };
	CHECK(sink && sink.get() != INVALID_HANDLE_VALUE);
	HANDLE inherited[] = { readEnd, sink.get() };
	STARTUPINFOEXW startup{};
	startup.StartupInfo.cb = sizeof(startup);
	startup.StartupInfo.lpDesktop = desktop.data();
	startup.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
	startup.StartupInfo.hStdInput = readEnd;
	startup.StartupInfo.hStdOutput = startup.StartupInfo.hStdError = sink.get();
	SIZE_T size{};
	InitializeProcThreadAttributeList(nullptr, 1, 0, &size);
	CHECK(size);
	std::vector<BYTE> storage(size);
	startup.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(storage.data());
	CHECK(InitializeProcThreadAttributeList(startup.lpAttributeList, 1, 0, &size));
	PROCESS_INFORMATION child{};
	auto command = L"\"" + launcher + L"\" --files-clipboard-v1";
	const auto start = GetTickCount64();
	const bool launched = UpdateProcThreadAttribute(startup.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
		inherited, sizeof(inherited), nullptr, nullptr) &&
		CreateProcessW(launcher.c_str(), command.data(), nullptr, nullptr, TRUE, EXTENDED_STARTUPINFO_PRESENT,
			nullptr, nullptr, &startup.StartupInfo, &child);
	DeleteProcThreadAttributeList(startup.lpAttributeList);
	CHECK(launched);
	winrt::handle process{ child.hProcess }, thread{ child.hThread };
	reader.close();

	// EmptyClipboard synchronously notifies the previous owner. Starve it only in the watchdog case.
	bool observedLock = false;
	DWORD result = WAIT_TIMEOUT;
	while (GetTickCount64() - start < 5000)
	{
		if (mode == Mode::BlockOwner)
		{
			DWORD pid{};
			if (auto hwnd = GetOpenClipboardWindow())
				GetWindowThreadProcessId(hwnd, &pid);
			observedLock |= pid == child.dwProcessId;
		}
		else
			pump();
		result = WaitForSingleObject(process.get(), 10);
		if (result != WAIT_TIMEOUT)
			break;
	}
	if (result != WAIT_OBJECT_0)
	{
		// Cleanup cannot produce a passing watchdog result.
		TerminateProcess(process.get(), 99);
		WaitForSingleObject(process.get(), 1500);
		CHECK(result == WAIT_OBJECT_0);
	}
	const auto elapsed = GetTickCount64() - start;
	DWORD code{};
	CHECK(GetExitCodeProcess(process.get(), &code));
	std::printf("exit=%lu elapsed=%llums ", code, elapsed);
	CHECK(code == expected);
	if (mode != Mode::Normal)
		CHECK(elapsed >= 2800 && elapsed < 5000);
	if (mode == Mode::BlockOwner)
	{
		CHECK(observedLock);
		CHECK(OpenClipboard(owner));
		CHECK(CloseClipboard());
		std::printf("child-lock observed, reopened before pump ");
		pump();
	}
}

static DWORD seed(const wchar_t* text)
{
	const auto size = (std::wcslen(text) + 1) * sizeof(wchar_t);
	auto memory = GlobalAlloc(GMEM_MOVEABLE, size);
	CHECK(memory);
	auto data = GlobalLock(memory);
	CHECK(data);
	std::memcpy(data, text, size);
	GlobalUnlock(memory);
	CHECK(OpenClipboard(owner));
	CHECK(EmptyClipboard());
	CHECK(SetClipboardData(CF_UNICODETEXT, memory));
	CHECK(CloseClipboard());
	CHECK(GetClipboardOwner() == owner);
	auto sequence = GetClipboardSequenceNumber();
	CHECK(sequence);
	return sequence;
}

static void preserved(DWORD sequence)
{
	constexpr wchar_t marker[] = L"newer";
	CHECK(OpenClipboard(owner));
	CHECK(GetClipboardSequenceNumber() == sequence);
	auto memory = GetClipboardData(CF_UNICODETEXT);
	CHECK(memory && GlobalSize(memory) >= sizeof(marker));
	auto data = GlobalLock(memory);
	CHECK(data);
	const bool intact = std::memcmp(data, marker, sizeof(marker)) == 0;
	GlobalUnlock(memory);
	CHECK(CloseClipboard());
	CHECK(intact);
	std::puts("newer data intact");
}

static void receive(const Paths& paths, DWORD effect)
{
	CHECK(OpenClipboard(owner));
	auto drop = static_cast<HDROP>(GetClipboardData(CF_HDROP));
	CHECK(drop && DragQueryFileW(drop, 0xffffffff, nullptr, 0) == paths.size());
	for (UINT i = 0; i < paths.size(); ++i)
	{
		std::wstring path(paths[i].size() + 1, L'\0');
		CHECK(DragQueryFileW(drop, i, path.data(), static_cast<UINT>(path.size())) == paths[i].size());
		path.pop_back();
		CHECK(path == paths[i]);
	}
	if (auto ids = GetClipboardData(RegisterClipboardFormatW(CFSTR_SHELLIDLIST)))
	{
		auto list = static_cast<const CIDA*>(GlobalLock(ids));
		CHECK(list && list->cidl == paths.size());
		for (UINT i = 0; i < paths.size(); ++i)
		{
			wchar_t path[MAX_PATH]{};
			auto pidl = reinterpret_cast<PCIDLIST_ABSOLUTE>(reinterpret_cast<const BYTE*>(list) + list->aoffset[i + 1]);
			CHECK(SHGetPathFromIDListW(pidl, path) && path == paths[i]);
		}
		GlobalUnlock(ids);
		std::printf("CIDA verified ");
	}
	auto memory = GetClipboardData(preferredEffect);
	CHECK(memory && GlobalSize(memory) >= sizeof(DWORD));
	auto data = static_cast<const DWORD*>(GlobalLock(memory));
	CHECK(data);
	const DWORD actual = *data;
	GlobalUnlock(memory);
	CHECK(CloseClipboard());
	CHECK(actual == effect);

	auto view = Clipboard::GetContent();
	CHECK(view.Contains(StandardDataFormats::StorageItems()));
	CHECK(view.RequestedOperation() == (effect == DROPEFFECT_MOVE ? DataPackageOperation::Move : DataPackageOperation::Copy));
	auto op = view.GetStorageItemsAsync();
	const auto start = GetTickCount64();
	while (op.Status() == winrt::Windows::Foundation::AsyncStatus::Started)
	{
		CHECK(GetTickCount64() - start < 5000);
		pump();
		Sleep(5);
	}
	auto items = op.GetResults();
	CHECK(items.Size() == paths.size());
	for (UINT i = 0; i < items.Size(); ++i)
		CHECK(items.GetAt(i).Path() == paths[i]);
	std::printf("Win32 + WinRT items=%zu effect=%lu\n", paths.size(), effect);
}

static void exercise(const fs::path& root)
{
	auto directory = root / L"資料 café";
	CHECK(fs::create_directory(directory));
	Paths paths{ directory.native() };
	for (int i = 0; i < 17; ++i)
	{
		auto file = root / (L"échantillon " + std::to_wstring(i) + L".txt");
		auto handle = CreateFileW(file.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
		CHECK(handle != INVALID_HANDLE_VALUE && CloseHandle(handle));
		paths.push_back(file.native());
	}

	const auto initial = GetClipboardSequenceNumber();
	std::printf("initial sequence=%lu formats=%d\n", initial, CountClipboardFormats());
	CHECK(initial == 0 && !GetClipboardOwner() && CountClipboardFormats() == 0);
	run("first copy", request(initial, DROPEFFECT_COPY, paths), 0);
	CHECK(GetClipboardSequenceNumber() != 0);
	receive(paths, DROPEFFECT_COPY);
	const auto replacement = seed(L"newer");
	run("stale first move", request(initial, DROPEFFECT_MOVE, paths), 3);
	preserved(replacement);

	for (DWORD effect : { DROPEFFECT_COPY, DROPEFFECT_MOVE })
	{
		auto sequence = seed(L"prior");
		run(effect == DROPEFFECT_COPY ? "copy" : "move", request(sequence, effect, paths), 0);
		CHECK(GetClipboardSequenceNumber() != sequence);
		receive(paths, effect);
		std::reverse(paths.begin(), paths.end());
	}

	const auto stale = request(seed(L"prior"), DROPEFFECT_MOVE, paths);
	const auto current = seed(L"newer");
	run("stale", stale, 3);
	preserved(current);

	const auto valid = request(current, DROPEFFECT_COPY, paths);
	auto invalid = valid;
	invalid[0] ^= 1;
	run("bad magic", invalid, 2);
	preserved(current);
	run("bad effect", request(current, 4, paths), 2);
	preserved(current);
	run("relative path", request(current, DROPEFFECT_COPY, { L"relative.txt" }), 2);
	preserved(current);
	invalid = valid;
	invalid[invalid.size() - sizeof(wchar_t)] = 'x';
	run("missing final NUL", invalid, 2);
	preserved(current);
	auto truncated = valid;
	truncated.resize(truncated.size() - sizeof(wchar_t));
	run("truncated", truncated, 2);
	preserved(current);
	run("stalled pipe", truncated, 6, Mode::StallInput);
	preserved(current);

	CHECK(OpenClipboard(owner));
	run("busy", valid, 4);
	CHECK(CloseClipboard());
	preserved(current);

	CHECK(GetClipboardOwner() == owner);
	run("blocked owner", valid, 6, Mode::BlockOwner);
	std::puts("OK");
	run("recovery", request(seed(L"prior"), DROPEFFECT_COPY, paths), 0);
	receive(paths, DROPEFFECT_COPY);
}

int wmain(int argc, wchar_t** argv)
{
	setvbuf(stdout, nullptr, _IONBF, 0);
	fs::path root;
	bool created = false;
	int status = 1;
	try
	{
		DWORD session{};
		CHECK(ProcessIdToSessionId(GetCurrentProcessId(), &session) && session == 0);
		CHECK(argc == 2 && fs::path(argv[1]).is_absolute() && fs::is_regular_file(argv[1]));
		launcher = argv[1];
		GUID guid{};
		wchar_t id[50]{};
		CHECK(SUCCEEDED(CoCreateGuid(&guid)) && StringFromGUID2(guid, id, 50));
		const auto station = L"FilesPrivateProbe_" + std::wstring(id);
		isolate(station);
		CHECK(SUCCEEDED(OleInitialize(nullptr)));
		winrt::init_apartment(winrt::apartment_type::single_threaded);
		owner = CreateWindowExW(0, L"STATIC", L"probe", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, nullptr, nullptr);
		CHECK(owner);
		checkName(GetProcessWindowStation(), station);
		preferredEffect = RegisterClipboardFormatW(CFSTR_PREFERREDDROPEFFECT);
		CHECK(preferredEffect);
		std::puts("session=0 private station verified");
		root = fs::absolute(station);
		created = fs::create_directory(root);
		CHECK(created);
		exercise(root);
		CHECK(DestroyWindow(owner));
		winrt::uninit_apartment();
		OleUninitialize();
		status = 0;
	}
	catch (const winrt::hresult_error& error)
	{
		std::printf("FAIL HRESULT=0x%08x\n", static_cast<unsigned>(error.code().value));
	}
	catch (...)
	{
		std::puts("FAIL clipboard probe");
	}
	if (created)
	{
		std::error_code error;
		fs::remove_all(root, error);
		if (error)
		{
			std::printf("FAIL fixture cleanup error=%d\n", error.value());
			return 1;
		}
	}
	if (!status)
		std::puts("PASS");
	return status;
}
