#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>

#include <algorithm>
#include <array>
#include <new>
#include <string>
#include <string_view>
#include <vector>

namespace
{
    constexpr CLSID ExeClsid = {0x8e6b7f5b, 0x254e, 0x4869, {0x85, 0xf8, 0x5e, 0x4a, 0x5a, 0xad, 0x21, 0xe2}};
    constexpr CLSID MsiClsid = {0x82eeb0ea, 0x079e, 0x4b08, {0xa0, 0xdd, 0xa0, 0xda, 0x13, 0x3a, 0xc4, 0xf2}};
    HMODULE module;
    LONG activeObjects;

    struct Command
    {
        const wchar_t* arguments;
        const wchar_t* label;
        bool prefixName = false;
    };

    constexpr Command CompressionCommands[] = {
        { L" --quick-create .zip", L".zip으로 압축하기(&Z)", true },
        { L" --quick-create .7z", L".7z으로 압축하기(&7)", true },
        { L" --create", L"DIMZip으로 압축하기(&L)…" }
    };

    // Several selected items: one archive each, or one archive for all of them.
    // The labels follow the single-item wording. The combined archive is named after the folder the items are in.
    constexpr Command MultipleCommands[] = {
        { L" --quick-create-each .zip", L"각각 .zip으로 압축하기(&Z)" },
        { L" --quick-create-each .7z", L"각각 .7z으로 압축하기(&7)" },
        { L" --quick-create-all .zip", L".zip으로 합쳐 압축하기(&A)", true },
        { L" --quick-create-all .7z", L".7z으로 합쳐 압축하기(&S)", true },
        { L" --create", L"DIMZip으로 압축하기(&L)…" }
    };

    constexpr Command ArchiveCommands[] = {
        { L" --quick-extract here", L"여기에 풀기(&X)" },
        { L" --quick-extract smart", L"알아서 풀기(&Z)" },
        { L" --quick-extract folder", L"\\에 풀기(&E)", true },
        { L" --extract-settings", L"DIMZip으로 압축 풀기(&B)…" },
        { L" --open-archive", L"DIMZip으로 열기" }
    };

    bool EndsWith(std::wstring_view name, std::wstring_view suffix)
    {
        return name.size() >= suffix.size() &&
            CompareStringOrdinal(name.data() + name.size() - suffix.size(), static_cast<int>(suffix.size()),
                suffix.data(), static_cast<int>(suffix.size()), TRUE) == CSTR_EQUAL;
    }

    size_t ArchiveStemLength(std::wstring_view name)
    {
        // Match the desktop extraction formats and ExtractFolderName naming.
        for (std::wstring_view extension : {L".tar.gz", L".zip.001", L".7z.001"})
            if (EndsWith(name, extension))
                return name.size() - extension.size();

        if (EndsWith(name, L".rar"))
        {
            const size_t extensionStart = name.size() - 4;
            size_t numberStart = extensionStart;
            while (numberStart > 0 && name[numberStart - 1] >= L'0' && name[numberStart - 1] <= L'9')
                --numberStart;
            if (numberStart < extensionStart && EndsWith(name.substr(0, numberStart), L".part"))
            {
                const auto number = name.substr(numberStart, extensionStart - numberStart);
                return number.back() == L'1' && number.find_first_not_of(L'0') == number.size() - 1
                    ? numberStart - 5 : std::wstring_view::npos;
            }
            return extensionStart;
        }

        for (std::wstring_view extension : {L".zip", L".apk", L".7z", L".dimz", L".tar", L".tgz", L".gz",
            L".bz2", L".xz", L".zst", L".zstd"})
            if (EndsWith(name, extension))
                return name.size() - extension.size();
        return std::wstring_view::npos;
    }

    bool IsFile(const std::wstring& path)
    {
        const auto attributes = GetFileAttributesW(path.c_str());
        return attributes != INVALID_FILE_ATTRIBUTES && !(attributes & FILE_ATTRIBUTE_DIRECTORY);
    }

    std::wstring_view ItemName(std::wstring_view path)
    {
        const auto end = path.find_last_not_of(L"\\/");
        if (end == std::wstring_view::npos)
            return {};
        const auto start = path.find_last_of(L"\\/", end) + 1;
        return path.substr(start, end - start + 1);
    }

    std::wstring MenuLabel(std::wstring name, const Command& command)
    {
        if (!command.prefixName)
            return command.label;

        constexpr size_t visibleNameLength = 30;
        if (name.size() > visibleNameLength)
        {
            size_t truncateAt = visibleNameLength;
            if (IS_HIGH_SURROGATE(name[truncateAt - 1]))
                --truncateAt;
            name.resize(truncateAt);
            name += L"…";
        }
        for (size_t index = name.find(L'&'); index != std::wstring::npos; index = name.find(L'&', index + 2))
            name.insert(index, 1, L'&');
        return name + command.label;
    }

    HBITMAP MenuIcon()
    {
        const int width = GetSystemMetrics(SM_CXSMICON);
        const int height = GetSystemMetrics(SM_CYSMICON);
        const HDC dc = CreateCompatibleDC(nullptr);
        if (!dc)
            return nullptr;

        // Explorer can retain this DLL across upgrades. Read the current app icon
        // as data on each new menu, without loading or executing the application.
        wchar_t path[MAX_PATH]{};
        const DWORD length = GetModuleFileNameW(module, path, ARRAYSIZE(path));
        HICON icon = nullptr;
        if (length && length < ARRAYSIZE(path))
        {
            auto name = wcsrchr(path, L'\\');
            if (name && wcscpy_s(name + 1, ARRAYSIZE(path) - (name + 1 - path), L"icons\\Dimzip.ico") == 0)
                icon = static_cast<HICON>(LoadImageW(nullptr, path, IMAGE_ICON, width, height, LR_LOADFROMFILE));
        }
        if (!icon)
            icon = static_cast<HICON>(LoadImageW(module, MAKEINTRESOURCEW(1), IMAGE_ICON, width, height, 0));
        if (!icon)
        {
            DeleteDC(dc);
            return nullptr;
        }
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        void* pixels = nullptr;
        HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, &pixels, nullptr, 0);
        if (bitmap)
        {
            ZeroMemory(pixels, static_cast<size_t>(width) * height * 4);
            const auto previous = SelectObject(dc, bitmap);
            DrawIconEx(dc, 0, 0, icon, width, height, 0, nullptr, DI_NORMAL);
            SelectObject(dc, previous);
        }
        DeleteDC(dc);
        DestroyIcon(icon);
        return bitmap;
    }

    void AppendPath(std::wstring& arguments, const std::wstring& path)
    {
        // Filesystem paths cannot contain quotes. A trailing backslash must be escaped before the closing quote.
        arguments += L" \"";
        arguments += path;
        const auto end = path.find_last_not_of(L'\\');
        arguments.append(end == std::wstring::npos ? path.size() : path.size() - end - 1, L'\\');
        arguments += L'"';
    }

    HRESULT Launch(const Command& command, const std::vector<std::wstring>& paths, HWND owner)
    {
        std::wstring executable(32768, L'\0');
        const DWORD length = GetModuleFileNameW(module, executable.data(), static_cast<DWORD>(executable.size()));
        if (!length || length == executable.size())
            return HRESULT_FROM_WIN32(GetLastError());
        executable.resize(length);
        const auto directory = executable.substr(0, executable.find_last_of(L'\\') + 1);
        executable = directory + L"Dimzip.exe";

        std::wstring arguments;
        AppendPath(arguments, executable);
        arguments.erase(0, 1);
        arguments += command.arguments;
        for (const auto& path : paths)
        {
            AppendPath(arguments, path);
            if (arguments.size() >= 32767)
            {
                MessageBoxW(owner, L"선택한 항목의 경로가 너무 깁니다. 항목 수를 줄이고 다시 시도해 주세요.",
                    L"DIMZip", MB_OK | MB_ICONWARNING);
                return S_OK;
            }
        }

        STARTUPINFOW startup{};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION process{};
        if (!CreateProcessW(executable.c_str(), arguments.data(), nullptr, nullptr, FALSE, 0,
            nullptr, directory.c_str(), &startup, &process))
            return HRESULT_FROM_WIN32(GetLastError());
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        return S_OK;
    }

    HRESULT CreateFolder(const std::wstring& parent, HWND owner)
    {
        std::wstring prefix = parent;
        if (prefix.back() != L'\\')
            prefix += L'\\';
        prefix += L"새 폴더";
        for (unsigned int number = 1; ; ++number)
        {
            const auto path = number == 1 ? prefix : prefix + L" (" + std::to_wstring(number) + L")";
            if (CreateDirectoryW(path.c_str(), nullptr))
            {
                SHChangeNotify(SHCNE_MKDIR, SHCNF_PATHW, path.c_str(), nullptr);
                return S_OK;
            }
            const DWORD error = GetLastError();
            if (error != ERROR_ALREADY_EXISTS && error != ERROR_FILE_EXISTS)
            {
                MessageBoxW(owner, L"이 위치에 새 폴더를 만들 수 없습니다.", L"DIMZip", MB_OK | MB_ICONWARNING);
                return S_OK;
            }
        }
    }

    class Menu final : public IShellExtInit, public IContextMenu
    {
    public:
        Menu() { InterlockedIncrement(&activeObjects); }
        ~Menu()
        {
            if (icon_)
                DeleteObject(icon_);
            InterlockedDecrement(&activeObjects);
        }

        STDMETHODIMP QueryInterface(REFIID iid, void** result) override
        {
            *result = nullptr;
            if (iid == IID_IUnknown || iid == IID_IShellExtInit)
                *result = static_cast<IShellExtInit*>(this);
            else if (iid == IID_IContextMenu)
                *result = static_cast<IContextMenu*>(this);
            else
                return E_NOINTERFACE;
            AddRef();
            return S_OK;
        }

        STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&references_); }

        STDMETHODIMP_(ULONG) Release() override
        {
            const auto remaining = InterlockedDecrement(&references_);
            if (!remaining)
                delete this;
            return remaining;
        }

        STDMETHODIMP Initialize(PCIDLIST_ABSOLUTE folder, IDataObject* data, HKEY) override
        {
            commandCount_ = 0;
            paths_.clear();
            folder_.clear();
            if (!data)
            {
                if (!folder)
                    return E_INVALIDARG;
                PWSTR path = nullptr;
                const auto result = SHGetNameFromIDList(folder, SIGDN_FILESYSPATH, &path);
                if (FAILED(result))
                    return result;
                try
                {
                    folder_ = path;
                }
                catch (const std::bad_alloc&)
                {
                    CoTaskMemFree(path);
                    return E_OUTOFMEMORY;
                }
                CoTaskMemFree(path);
                return folder_.empty() ? E_INVALIDARG : S_OK;
            }
            FORMATETC format{CF_HDROP, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL};
            STGMEDIUM medium{};
            const HRESULT received = data->GetData(&format, &medium);
            if (FAILED(received))
                return received;

            const auto finish = [&medium](HRESULT result) { ReleaseStgMedium(&medium); return result; };
            const auto drop = static_cast<HDROP>(medium.hGlobal);
            const UINT count = DragQueryFileW(drop, 0xffffffff, nullptr, 0);
            try
            {
                std::vector<std::wstring> selection;
                for (UINT index = 0; index < count; ++index)
                {
                    const UINT length = DragQueryFileW(drop, index, nullptr, 0);
                    if (!length)
                        return finish(E_FAIL);
                    std::wstring path(length + 1, L'\0');
                    if (DragQueryFileW(drop, index, path.data(), length + 1) != length)
                        return finish(E_FAIL);
                    path.resize(length);
                    if (path.find(L'"') != std::wstring::npos)
                        return finish(E_INVALIDARG);
                    selection.push_back(std::move(path));
                }
                paths_ = std::move(selection);
                return finish(paths_.empty() ? E_INVALIDARG : S_OK);
            }
            catch (const std::bad_alloc&)
            {
                return finish(E_OUTOFMEMORY);
            }
        }

        STDMETHODIMP QueryContextMenu(HMENU menu, UINT index, UINT first, UINT last, UINT flags) override
        {
            commandCount_ = 0;
            if ((flags & (CMF_DEFAULTONLY | CMF_NOVERBS | CMF_VERBSONLY)) || first > last)
                return S_OK;
            if (!folder_.empty())
            {
                // Put the background shortcut above Explorer's standard items.
                if (InsertItem(menu, 0, first, L"새 폴더(&N)"))
                    commandCount_ = 1;
                return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, commandCount_);
            }
            if (paths_.empty())
                return S_OK;
            try
            {
                const auto& path = paths_.front();
                const auto name = ItemName(path);
                if (name.empty())
                    return S_OK;
                const bool single = paths_.size() == 1;
                if (!single && std::all_of(paths_.begin(), paths_.end(), [](const auto& selected) {
                    return ArchiveStemLength(ItemName(selected)) != std::wstring_view::npos && IsFile(selected);
                }))
                    return S_OK;

                const auto stemLength = single ? ArchiveStemLength(name) : std::wstring_view::npos;
                const bool archive = stemLength != std::wstring_view::npos && IsFile(path);
                const bool quick = single && name.back() != L':' && last - first >= 2;
                const bool several = !single && last - first >= std::size(MultipleCommands) - 1;
                const Command* firstCommand = archive ? ArchiveCommands : several ? MultipleCommands
                    : quick ? CompressionCommands : CompressionCommands + 2;
                const Command* endCommand = archive ? std::end(ArchiveCommands)
                    : several ? std::end(MultipleCommands) : std::end(CompressionCommands);
                std::wstring labelName(name);
                if (several)
                {
                    // Same name the desktop gives the combined archive: the parent folder, or the first item on a drive root.
                    const auto parent = ItemName(std::wstring_view(path).substr(0, path.find_last_of(L"\\/")));
                    if (!parent.empty() && parent.back() != L':')
                        labelName = parent;
                }
                if (archive)
                {
                    const auto stemEnd = name.substr(0, stemLength).find_last_not_of(L" .");
                    if (stemEnd == std::wstring::npos)
                        labelName += L" 풀기";
                    else
                        labelName.resize(stemEnd + 1);
                }
                for (auto command = firstCommand; command != endCommand && commandCount_ <= last - first; ++command)
                {
                    auto label = MenuLabel(labelName, *command);
                    if (!InsertItem(menu, index + commandCount_, first + commandCount_, label.c_str()))
                        break;
                    commands_[commandCount_++] = command;
                }
            }
            catch (const std::bad_alloc&)
            {
                if (!commandCount_)
                    return E_OUTOFMEMORY;
            }
            return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, commandCount_);
        }

        STDMETHODIMP InvokeCommand(CMINVOKECOMMANDINFO* info) override
        {
            if (!info || !IS_INTRESOURCE(info->lpVerb) || LOWORD(info->lpVerb) >= commandCount_)
                return E_INVALIDARG;
            try
            {
                if (!folder_.empty())
                    return CreateFolder(folder_, info->hwnd);
                return Launch(*commands_[LOWORD(info->lpVerb)], paths_, info->hwnd);
            }
            catch (const std::bad_alloc&)
            {
                return E_OUTOFMEMORY;
            }
        }

        STDMETHODIMP GetCommandString(UINT_PTR, UINT, UINT*, LPSTR, UINT) override { return E_NOTIMPL; }

    private:
        bool InsertItem(HMENU menu, UINT index, UINT id, const wchar_t* label)
        {
            if (!icon_)
                icon_ = MenuIcon();
            MENUITEMINFOW item{};
            item.cbSize = sizeof(item);
            item.fMask = MIIM_ID | MIIM_STRING;
            item.wID = id;
            item.dwTypeData = const_cast<wchar_t*>(label);
            if (icon_)
            {
                item.fMask |= MIIM_BITMAP;
                item.hbmpItem = icon_;
            }
            return InsertMenuItemW(menu, index, TRUE, &item) != FALSE;
        }

        LONG references_ = 1;
        std::vector<std::wstring> paths_;
        std::wstring folder_;
        std::array<const Command*, std::max(std::size(ArchiveCommands), std::size(MultipleCommands))> commands_{};
        UINT commandCount_ = 0;
        HBITMAP icon_ = nullptr;
    };

    class Factory final : public IClassFactory
    {
    public:
        Factory() { InterlockedIncrement(&activeObjects); }
        ~Factory() { InterlockedDecrement(&activeObjects); }

        STDMETHODIMP QueryInterface(REFIID iid, void** result) override
        {
            *result = nullptr;
            if (iid != IID_IUnknown && iid != IID_IClassFactory)
                return E_NOINTERFACE;
            *result = this;
            AddRef();
            return S_OK;
        }

        STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&references_); }

        STDMETHODIMP_(ULONG) Release() override
        {
            const auto remaining = InterlockedDecrement(&references_);
            if (!remaining)
                delete this;
            return remaining;
        }

        STDMETHODIMP CreateInstance(IUnknown* outer, REFIID iid, void** result) override
        {
            *result = nullptr;
            if (outer)
                return CLASS_E_NOAGGREGATION;
            auto menu = new (std::nothrow) Menu;
            if (!menu)
                return E_OUTOFMEMORY;
            const auto query = menu->QueryInterface(iid, result);
            menu->Release();
            return query;
        }

        STDMETHODIMP LockServer(BOOL lock) override
        {
            if (lock)
                InterlockedIncrement(&activeObjects);
            else
                InterlockedDecrement(&activeObjects);
            return S_OK;
        }

    private:
        LONG references_ = 1;
    };
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
        module = instance;
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result)
{
    *result = nullptr;
    if (clsid != ExeClsid && clsid != MsiClsid)
        return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = new (std::nothrow) Factory;
    if (!factory)
        return E_OUTOFMEMORY;
    const auto query = factory->QueryInterface(iid, result);
    factory->Release();
    return query;
}

STDAPI DllCanUnloadNow()
{
    return InterlockedCompareExchange(&activeObjects, 0, 0) == 0 ? S_OK : S_FALSE;
}
