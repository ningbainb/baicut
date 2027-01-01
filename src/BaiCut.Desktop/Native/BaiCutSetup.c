// BaiCut native single-EXE Windows installer & uninstaller.
// Per-user install (no admin required), preserves user Data & Recordings in %LocalAppData%\BaiCut & Videos\BaiCut.
// Self-appended ZIP payload uses a 28-byte footer: "BAICUTSETUP1" (12B) + uint64 offset + uint64 length.
#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <commctrl.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <shellapi.h>
#include <tlhelp32.h>
#include <stdint.h>
#include <wchar.h>
#include <stdlib.h>

#define APP_DISPLAY_NAME    L"BaiCut"
#include "BaiCutBuildVersion.h"
#define APP_PUBLISHER       L"BaiCut"
#define UNINSTALL_REG_KEY   L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\BaiCut"
#define FOOTER_MAGIC        "BAICUTSETUP1"
#define FOOTER_SIZE         28

#define IDC_PATH_EDIT       101
#define IDC_BROWSE_BTN      102
#define IDC_CHK_DESKTOP     103
#define IDC_CHK_STARTMENU   104
#define IDC_CHK_LAUNCH      105
#define IDC_PROGRESS        106
#define IDC_STATUS          107
#define IDC_INSTALL_BTN     108
#define IDC_CANCEL_BTN      109

#define WM_INSTALL_STATUS   (WM_APP + 1)
#define WM_INSTALL_DONE     (WM_APP + 2)

#pragma pack(push, 1)
typedef struct {
    char magic[12];
    uint64_t offset;
    uint64_t length;
} PayloadFooter;
#pragma pack(pop)

static HWND g_wnd = NULL;
static HFONT g_fontTitle = NULL;
static HFONT g_fontSub = NULL;
static HFONT g_fontUI = NULL;
static UINT g_dpi = 96;
static volatile BOOL g_installing = FALSE;
static BOOL g_silent = FALSE;
static BOOL g_noDesktop = FALSE;
static BOOL g_noStart = FALSE;
static BOOL g_noStartMenu = FALSE;
static BOOL g_uninstall = FALSE;
static BOOL g_isolated = FALSE;
static BOOL g_fromApp = FALSE;
static const WCHAR *const payload[] = {
#include "payload.inc"
};
static WCHAR g_installDir[MAX_PATH] = {0};

static int S(int px) {
    return MulDiv(px, (int)g_dpi, 96);
}

static void SetStatusAsync(const WCHAR *msg, int pct) {
    if (!g_wnd) return;
    WCHAR *copy = _wcsdup(msg);
    PostMessageW(g_wnd, WM_INSTALL_STATUS, (WPARAM)pct, (LPARAM)copy);
}

static BOOL PathJoinW(WCHAR *dst, size_t cap, const WCHAR *a, const WCHAR *b) {
    size_t la = wcslen(a);
    BOOL needSlash = la > 0 && a[la - 1] != L'\\' && a[la - 1] != L'/';
    int n = swprintf(dst, cap, needSlash ? L"%ls\\%ls" : L"%ls%ls", a, b);
    return n > 0 && (size_t)n < cap;
}

static void EnsureDirTreeW(const WCHAR *dir) {
    WCHAR buf[MAX_PATH];
    wcsncpy(buf, dir, MAX_PATH - 1);
    buf[MAX_PATH - 1] = 0;
    size_t len = wcslen(buf);
    for (size_t i = 3; i < len; i++) {
        if (buf[i] == L'\\' || buf[i] == L'/') {
            WCHAR c = buf[i];
            buf[i] = 0;
            CreateDirectoryW(buf, NULL);
            buf[i] = c;
        }
    }
    CreateDirectoryW(buf, NULL);
}

static void DeleteTreeW(const WCHAR *dir) {
    DWORD attr = GetFileAttributesW(dir);
    if (attr == INVALID_FILE_ATTRIBUTES || (attr & FILE_ATTRIBUTE_REPARSE_POINT)) return;
    WCHAR pattern[MAX_PATH];
    if (!PathJoinW(pattern, MAX_PATH, dir, L"*")) return;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h == INVALID_HANDLE_VALUE) {
        RemoveDirectoryW(dir);
        return;
    }
    do {
        if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
        WCHAR child[MAX_PATH];
        if (!PathJoinW(child, MAX_PATH, dir, fd.cFileName)) continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
            DeleteTreeW(child);
        } else {
            SetFileAttributesW(child, FILE_ATTRIBUTE_NORMAL);
            DeleteFileW(child);
        }
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    RemoveDirectoryW(dir);
}

// Never force-close an editor, an export or a running recording to replace files.
static BOOL InUseW(const WCHAR *dir) {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return TRUE;
    PROCESSENTRY32W pe = {0}; pe.dwSize = sizeof(pe);
    BOOL busy = FALSE;
    if (Process32FirstW(snap, &pe)) do {
        if (_wcsicmp(pe.szExeFile, L"BaiCut.exe") && _wcsicmp(pe.szExeFile, L"BaiCut.Editor.exe")) continue;
        HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pe.th32ProcessID);
        if (!proc) continue;
        WCHAR path[MAX_PATH]; DWORD n = MAX_PATH;
        size_t len = wcslen(dir);
        if (QueryFullProcessImageNameW(proc, 0, path, &n) && n > len && path[len] == L'\\' &&
            !_wcsnicmp(dir, path, len)) busy = TRUE;
        CloseHandle(proc);
    } while (!busy && Process32NextW(snap, &pe));
    CloseHandle(snap);
    return busy;
}

static BOOL SafeTargetW(const WCHAR *base, const WCHAR *file, WCHAR *dest) {
    if (!PathJoinW(dest, MAX_PATH, base, file)) return FALSE;
    for (WCHAR *p = dest + wcslen(base); ; ++p) {
        if (*p && *p != L'\\') continue;
        WCHAR c = *p; *p = 0;
        DWORD a = GetFileAttributesW(dest);
        *p = c;
        if (a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_REPARSE_POINT)) return FALSE;
        if (!c) return TRUE;
    }
}

static void EnsureParentW(const WCHAR *file) {
    WCHAR parent[MAX_PATH];
    wcscpy(parent, file);
    WCHAR *slash = wcsrchr(parent, L'\\');
    if (slash) { *slash = 0; EnsureDirTreeW(parent); }
}

// Only this dedicated, profile-free child can be terminated on timeout. It
// reports readiness after creating a real WinUI window and pumping its dispatcher.
static BOOL CheckRuntimeW(const WCHAR *dest) {
    WCHAR exe[MAX_PATH], args[MAX_PATH + 64];
    if (!SafeTargetW(dest, L"App\\BaiCut.exe", exe)) return FALSE;
    // Shell error dialogs (including the 16-bit compatibility dialog for a
    // truncated apphost) must never block an unattended transaction.
    DWORD kind = 0;
    if (!GetBinaryTypeW(exe, &kind) || kind != SCS_64BIT_BINARY) return FALSE;
    if (swprintf(args, ARRAYSIZE(args), L"\"%ls\" --baicut-update-probe", exe) <= 0) return FALSE;
    STARTUPINFOW si = { sizeof(si) };
    PROCESS_INFORMATION pi = {0};
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    UINT previous = GetErrorMode();
    SetErrorMode(previous | SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    BOOL suppress = GetEnvironmentVariableW(L"DOTNET_DISABLE_GUI_ERRORS", NULL, 0) == 0;
    if (suppress) SetEnvironmentVariableW(L"DOTNET_DISABLE_GUI_ERRORS", L"1");
    BOOL created = CreateProcessW(exe, args, NULL, NULL, FALSE, 0, NULL, dest, &si, &pi);
    if (suppress) SetEnvironmentVariableW(L"DOTNET_DISABLE_GUI_ERRORS", NULL);
    SetErrorMode(previous);
    if (!created) return FALSE;
    CloseHandle(pi.hThread);
    DWORD status = WaitForSingleObject(pi.hProcess, 45000), code = 1;
    if (status == WAIT_OBJECT_0) GetExitCodeProcess(pi.hProcess, &code);
    else {
        TerminateProcess(pi.hProcess, 1);
        WaitForSingleObject(pi.hProcess, 5000);
    }
    CloseHandle(pi.hProcess);
    return code == 73;
}

// For an interactive upgrade only, also watch the requested normal launch.
// The profile-free probe already proved UI readiness. A user who closes the
// recorder normally is successful; never terminate a real user process.
static BOOL StartRecorderW(const WCHAR *dest) {
    WCHAR exe[MAX_PATH], args[MAX_PATH + 3];
    if (!SafeTargetW(dest, L"App\\BaiCut.exe", exe)) return FALSE;
    if (swprintf(args, ARRAYSIZE(args), L"\"%ls\"", exe) <= 0) return FALSE;
    STARTUPINFOW si = { sizeof(si) };
    PROCESS_INFORMATION pi = {0};
    if (!CreateProcessW(exe, args, NULL, NULL, FALSE, 0, NULL, dest, &si, &pi)) return FALSE;
    CloseHandle(pi.hThread);
    DWORD code = 0;
    if (WaitForSingleObject(pi.hProcess, 3500) == WAIT_OBJECT_0) GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    return code == 0;
}

// Use the same per-user marker as the app. No trace, hardware details or media
// are collected. Isolated installation tests never touch the user's preferences.
static void RecordOutcomeW(BOOL failed) {
    WCHAR local[MAX_PATH], dir[MAX_PATH], file[MAX_PATH];
    if (g_isolated || FAILED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, local)) ||
        !SafeTargetW(local, L"BaiCut\\Updates", dir)) return;
    EnsureDirTreeW(dir);
    if (!SafeTargetW(dir, L"rollback", file)) return;
    char version[96];
    int n = WideCharToMultiByte(CP_UTF8, 0, APP_VERSION, -1, version, sizeof(version), NULL, NULL);
    if (n <= 1) return;
    if (!failed) {
        char previous[96]; DWORD bytes = 0;
        HANDLE f = CreateFileW(file, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
        if (f == INVALID_HANDLE_VALUE) return;
        BOOL match = ReadFile(f, previous, sizeof(previous), &bytes, NULL) &&
            bytes == (DWORD)(n - 1) && memcmp(previous, version, bytes) == 0;
        CloseHandle(f);
        if (match) DeleteFileW(file);
        return;
    }
    HANDLE f = CreateFileW(file, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        DWORD written;
        WriteFile(f, version, (DWORD)(n - 1), &written, NULL);
        CloseHandle(f);
    }
}

static BOOL RestoreFileW(const WCHAR *from, const WCHAR *to) {
    for (int tries = 0; ; ++tries) {
        if (MoveFileW(from, to)) return TRUE;
        DWORD error = GetLastError();
        if (tries == 12 || (error != ERROR_SHARING_VIOLATION && error != ERROR_ACCESS_DENIED)) return FALSE;
        Sleep(80);
    }
}

// Keep the full displaced payload on the same volume until the new build is responsive.
static BOOL CommitPayloadW(const WCHAR *stage, const WCHAR *dest, BOOL update, BOOL launchAfter, BOOL *restored, BOOL *startupFailed) {
    const size_t count = ARRAYSIZE(payload) + 1;
    BOOL old[ARRAYSIZE(payload) + 1] = { FALSE };
    BOOL placed[ARRAYSIZE(payload) + 1] = { FALSE };
    WCHAR backup[MAX_PATH], src[MAX_PATH], dst[MAX_PATH], saved[MAX_PATH];
    *restored = TRUE;
    if (!SafeTargetW(dest, L".baicut-recovery", backup) || !CreateDirectoryW(backup, NULL)) {
        *restored = FALSE;
        return FALSE;
    }
    size_t i = 0;
    for (; i < count; ++i) {
        const WCHAR *entry = i == count - 1 ? L"Uninstall.exe" : payload[i];
        if (!_wcsicmp(entry, L"App\\BaiCut.portable")) continue;
        if (!SafeTargetW(stage, entry, src) || !SafeTargetW(dest, entry, dst) ||
            !SafeTargetW(backup, entry, saved)) break;
        DWORD input = GetFileAttributesW(src), existing = GetFileAttributesW(dst);
        if (input == INVALID_FILE_ATTRIBUTES || (input & FILE_ATTRIBUTE_DIRECTORY)) break;
        if (existing != INVALID_FILE_ATTRIBUTES) {
            if (!update || (existing & FILE_ATTRIBUTE_DIRECTORY)) break;
            EnsureParentW(saved);
            if (!MoveFileW(dst, saved)) break;
            old[i] = TRUE;
        } else EnsureParentW(dst);
        if (!MoveFileW(src, dst)) break;
        placed[i] = TRUE;
    }
    if (i == count) {
        if (update) SetStatusAsync(L"正在验证新版启动与界面响应…", 84);
        if (!update || (CheckRuntimeW(dest) && (!launchAfter || StartRecorderW(dest)))) {
            DeleteTreeW(backup);
            return TRUE;
        }
        *startupFailed = TRUE;
        SetStatusAsync(L"新版未能启动，正在恢复旧版…", 86);
        i = count - 1;
    }

    // Including i is important: the old file may already be in the backup.
    for (size_t n = i + 1; n > 0; --n) {
        const size_t j = n - 1;
        if (!old[j] && !placed[j]) continue;
        const WCHAR *entry = j == count - 1 ? L"Uninstall.exe" : payload[j];
        if (!SafeTargetW(stage, entry, src) || !SafeTargetW(dest, entry, dst) ||
            !SafeTargetW(backup, entry, saved) ||
            (placed[j] && !RestoreFileW(dst, src)) || (old[j] && !RestoreFileW(saved, dst))) {
            *restored = FALSE; // Never remove an unreturned original.
        }
    }
    if (*restored) DeleteTreeW(backup);
    return FALSE;
}

static BOOL CreateShortcutW(const WCHAR *lnkPath, const WCHAR *targetExe, const WCHAR *args, const WCHAR *workDir, const WCHAR *iconPath, const WCHAR *desc) {
    IShellLinkW *psl = NULL;
    IPersistFile *ppf = NULL;
    HRESULT hr = CoCreateInstance(&CLSID_ShellLink, NULL, CLSCTX_INPROC_SERVER, &IID_IShellLinkW, (void **)&psl);
    if (FAILED(hr) || !psl) return FALSE;
    psl->lpVtbl->SetPath(psl, targetExe);
    if (args && *args) psl->lpVtbl->SetArguments(psl, args);
    if (workDir && *workDir) psl->lpVtbl->SetWorkingDirectory(psl, workDir);
    if (iconPath && *iconPath) psl->lpVtbl->SetIconLocation(psl, iconPath, 0);
    if (desc && *desc) psl->lpVtbl->SetDescription(psl, desc);
    hr = psl->lpVtbl->QueryInterface(psl, &IID_IPersistFile, (void **)&ppf);
    if (SUCCEEDED(hr) && ppf) {
        hr = ppf->lpVtbl->Save(ppf, lnkPath, TRUE);
        ppf->lpVtbl->Release(ppf);
    }
    psl->lpVtbl->Release(psl);
    if (SUCCEEDED(hr)) SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, lnkPath, NULL);
    return SUCCEEDED(hr);
}

static BOOL ReadFooter(HANDLE hFile, PayloadFooter *outFooter) {
    LARGE_INTEGER size;
    if (!GetFileSizeEx(hFile, &size) || size.QuadPart < FOOTER_SIZE) return FALSE;
    LARGE_INTEGER pos;
    pos.QuadPart = size.QuadPart - FOOTER_SIZE;
    if (!SetFilePointerEx(hFile, pos, NULL, FILE_BEGIN)) return FALSE;
    DWORD read = 0;
    if (!ReadFile(hFile, outFooter, FOOTER_SIZE, &read, NULL) || read != FOOTER_SIZE) return FALSE;
    if (memcmp(outFooter->magic, FOOTER_MAGIC, 12) != 0) return FALSE;
    if (outFooter->offset == 0 || outFooter->length == 0 || outFooter->offset + outFooter->length > (uint64_t)size.QuadPart - FOOTER_SIZE) return FALSE;
    return TRUE;
}

static BOOL CopyRangeToFile(HANDLE src, uint64_t offset, uint64_t length, const WCHAR *dstPath) {
    LARGE_INTEGER pos;
    pos.QuadPart = (LONGLONG)offset;
    if (!SetFilePointerEx(src, pos, NULL, FILE_BEGIN)) return FALSE;
    HANDLE dst = CreateFileW(dstPath, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (dst == INVALID_HANDLE_VALUE) return FALSE;
    BYTE buf[65536];
    uint64_t rem = length;
    BOOL ok = TRUE;
    while (rem > 0) {
        DWORD chunk = rem > sizeof(buf) ? (DWORD)sizeof(buf) : (DWORD)rem;
        DWORD got = 0, put = 0;
        if (!ReadFile(src, buf, chunk, &got, NULL) || got == 0) { ok = FALSE; break; }
        if (!WriteFile(dst, buf, got, &put, NULL) || put != got) { ok = FALSE; break; }
        rem -= got;
    }
    CloseHandle(dst);
    return ok;
}

static BOOL RunTarExtract(const WCHAR *zipPath, const WCHAR *destDir) {
    WCHAR cmd[MAX_PATH * 3 + 64];
    swprintf(cmd, MAX_PATH * 3 + 64, L"C:\\Windows\\System32\\tar.exe -xf \"%ls\" -C \"%ls\"", zipPath, destDir);
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    ZeroMemory(&si, sizeof(si));
    ZeroMemory(&pi, sizeof(pi));
    si.cb = sizeof(si);
    if (!CreateProcessW(NULL, cmd, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi)) return FALSE;
    WaitForSingleObject(pi.hProcess, 120000);
    DWORD code = 1;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return code == 0;
}

static void RegSetStrW(HKEY key, const WCHAR *name, const WCHAR *val) {
    RegSetValueExW(key, name, 0, REG_SZ, (const BYTE *)val, (DWORD)((wcslen(val) + 1) * sizeof(WCHAR)));
}

static void RegisterUninstaller(const WCHAR *installDir, const WCHAR *uninstallExe, const WCHAR *iconPath) {
    HKEY key = NULL;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, UNINSTALL_REG_KEY, 0, NULL, 0, KEY_WRITE, NULL, &key, NULL) != ERROR_SUCCESS) return;
    WCHAR cmd[MAX_PATH + 32];
    swprintf(cmd, MAX_PATH + 32, L"\"%ls\" /UNINSTALL", uninstallExe);
    RegSetStrW(key, L"DisplayName", APP_DISPLAY_NAME);
    RegSetStrW(key, L"DisplayVersion", APP_VERSION);
    RegSetStrW(key, L"Publisher", APP_PUBLISHER);
    RegSetStrW(key, L"DisplayIcon", iconPath);
    RegSetStrW(key, L"InstallLocation", installDir);
    RegSetStrW(key, L"UninstallString", cmd);
    DWORD one = 1, estKb = 96800;
    RegSetValueExW(key, L"NoModify", 0, REG_DWORD, (const BYTE *)&one, sizeof(one));
    RegSetValueExW(key, L"NoRepair", 0, REG_DWORD, (const BYTE *)&one, sizeof(one));
    RegSetValueExW(key, L"EstimatedSize", 0, REG_DWORD, (const BYTE *)&estKb, sizeof(estKb));
    RegCloseKey(key);
}

static BOOL PerformInstall(const WCHAR *installDir, BOOL mkDesktop, BOOL mkStartMenu, BOOL launchAfter, WCHAR *errOut, size_t errCap) {
    CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    WCHAR selfPath[MAX_PATH];
    GetModuleFileNameW(NULL, selfPath, MAX_PATH);
    HANDLE hSelf = CreateFileW(selfPath, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (hSelf == INVALID_HANDLE_VALUE) {
        wcsncpy(errOut, L"无法读取安装程序自身文件。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }
    PayloadFooter footer;
    if (!ReadFooter(hSelf, &footer)) {
        CloseHandle(hSelf);
        wcsncpy(errOut, L"安装包数据损坏或不完整。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }

    SetStatusAsync(L"正在检查安装目录…", 10);
    WCHAR target[MAX_PATH], uninstaller[MAX_PATH];
    BOOL update = SafeTargetW(installDir, L"Uninstall.exe", uninstaller) &&
        GetFileAttributesW(uninstaller) != INVALID_FILE_ATTRIBUTES &&
        SafeTargetW(installDir, L"BaiCut.exe", target) && GetFileAttributesW(target) != INVALID_FILE_ATTRIBUTES;
    // The caller exits normally after launching setup. Do not race that exit.
    if (g_fromApp) {
        for (int tries = 0; tries < 80 && InUseW(installDir); ++tries) Sleep(125);
    }
    BOOL ok = wcslen(installDir) > 3 && !InUseW(installDir) &&
        SafeTargetW(installDir, L"Uninstall.exe", uninstaller) &&
        (update || GetFileAttributesW(uninstaller) == INVALID_FILE_ATTRIBUTES);
    for (size_t i = 0; ok && i < ARRAYSIZE(payload); i++) {
        ok = SafeTargetW(installDir, payload[i], target) &&
            (update || GetFileAttributesW(target) == INVALID_FILE_ATTRIBUTES);
    }
    if (!ok) {
        CloseHandle(hSelf);
        wcsncpy(errOut, L"请先退出 BaiCut，再选择空目录或原安装目录。便携版请另行解压。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }

    WCHAR stageDir[MAX_PATH], tempZip[MAX_PATH], name[64], marker[MAX_PATH];
    EnsureDirTreeW(installDir);
    swprintf(name, ARRAYSIZE(name), L".baicut-stage-%lu-%lu", GetCurrentProcessId(), GetTickCount());
    if (!SafeTargetW(installDir, L"App\\BaiCut.portable", marker) ||
        GetFileAttributesW(marker) != INVALID_FILE_ATTRIBUTES ||
        !SafeTargetW(installDir, name, stageDir) ||
        !PathJoinW(tempZip, MAX_PATH, stageDir, L"payload.zip") ||
        !CreateDirectoryW(stageDir, NULL)) {
        CloseHandle(hSelf);
        wcsncpy(errOut, L"无法创建独立的安装暂存目录，请重新启动安装程序。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }

    SetStatusAsync(L"正在准备安装文件…", 28);
    if (!CopyRangeToFile(hSelf, footer.offset, footer.length, tempZip)) {
        CloseHandle(hSelf);
        DeleteTreeW(stageDir);
        wcsncpy(errOut, L"无法写出临时安装包，请检查磁盘空间。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }

    SetStatusAsync(L"正在解压程序组件…", 52);
    if (!RunTarExtract(tempZip, stageDir)) {
        CloseHandle(hSelf);
        DeleteTreeW(stageDir);
        wcsncpy(errOut, L"解压安装文件失败，请确认目标磁盘空间充足。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }
    DeleteFileW(tempZip);

    // Persist the new uninstaller in staging first. A locked or incomplete file
    // must not silently turn the new release into a partially installed one.
    WCHAR stub[MAX_PATH], uninstallExe[MAX_PATH];
    ok = SafeTargetW(stageDir, L"Uninstall.exe", stub) &&
         SafeTargetW(installDir, L"Uninstall.exe", uninstallExe) &&
         CopyRangeToFile(hSelf, 0, footer.offset, stub);
    CloseHandle(hSelf);
    SetStatusAsync(L"正在安装到目标目录…", 76);
    BOOL restored = TRUE, startupFailed = FALSE;
    ok = ok && !InUseW(installDir) && CommitPayloadW(stageDir, installDir, update, launchAfter, &restored, &startupFailed);
    if (update && (ok || startupFailed || g_fromApp)) RecordOutcomeW(!ok);
    DeleteTreeW(stageDir);
    if (!ok) {
        wcsncpy(errOut, startupFailed && restored ? L"新版启动检查未通过，已恢复旧版。您的工程与录制未更改。"
                          : restored ? L"安装未完成。请关闭占用文件的程序并检查可用空间后重试。"
                                : L"安装未完成。请保留安装目录下的 .baicut-recovery 备份并检查文件占用。", errCap - 1);
        CoUninitialize();
        return FALSE;
    }

    SetStatusAsync(L"正在创建快捷方式与卸载信息…", 90);
    WCHAR recExe[MAX_PATH], edExe[MAX_PATH], iconPath[MAX_PATH];
    PathJoinW(recExe, MAX_PATH, installDir, L"BaiCut.exe");
    PathJoinW(edExe, MAX_PATH, installDir, L"BaiCut.Editor.exe");
    PathJoinW(iconPath, MAX_PATH, installDir, L"App\\Assets\\BaiCut.ico");

    if (!g_isolated) SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, iconPath, NULL);
    if (mkDesktop) {
        WCHAR desk[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_DESKTOPDIRECTORY, NULL, 0, desk))) {
            WCHAR lnk1[MAX_PATH], lnk2[MAX_PATH];
            PathJoinW(lnk1, MAX_PATH, desk, L"BaiCut 录屏.lnk");
            PathJoinW(lnk2, MAX_PATH, desk, L"BaiCut 剪辑台.lnk");
            CreateShortcutW(lnk1, recExe, L"", installDir, iconPath, L"BaiCut 屏幕录制");
            CreateShortcutW(lnk2, edExe, L"", installDir, iconPath, L"BaiCut 视频剪辑台");
        }
    }
    if (mkStartMenu) {
        WCHAR programs[MAX_PATH], group[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAMS, NULL, 0, programs))) {
            PathJoinW(group, MAX_PATH, programs, L"BaiCut");
            EnsureDirTreeW(group);
            WCHAR lnk1[MAX_PATH], lnk2[MAX_PATH], lnk3[MAX_PATH];
            PathJoinW(lnk1, MAX_PATH, group, L"BaiCut 录屏.lnk");
            PathJoinW(lnk2, MAX_PATH, group, L"BaiCut 剪辑台.lnk");
            PathJoinW(lnk3, MAX_PATH, group, L"卸载 BaiCut.lnk");
            CreateShortcutW(lnk1, recExe, L"", installDir, iconPath, L"BaiCut 屏幕录制");
            CreateShortcutW(lnk2, edExe, L"", installDir, iconPath, L"BaiCut 视频剪辑台");
            CreateShortcutW(lnk3, uninstallExe, L"/UNINSTALL", installDir, iconPath, L"卸载 BaiCut");
        }
    }

    if (!g_isolated) RegisterUninstaller(installDir, uninstallExe, iconPath);
    SetStatusAsync(L"安装完成！", 100);

    if (launchAfter && !update) {
        ShellExecuteW(NULL, L"open", recExe, NULL, installDir, SW_SHOWNORMAL);
    }
    CoUninitialize();
    return TRUE;
}

static int PerformUninstall(void) {
    WCHAR selfPath[MAX_PATH], installDir[MAX_PATH];
    GetModuleFileNameW(NULL, selfPath, MAX_PATH);
    wcsncpy(installDir, selfPath, MAX_PATH - 1);
    installDir[MAX_PATH - 1] = 0;
    WCHAR *slash = wcsrchr(installDir, L'\\');
    if (slash) *slash = 0;

    if (!g_silent) {
        int r = MessageBoxW(NULL,
            L"确定要卸载 BaiCut 吗？\n\n您的设置、按需下载的模型及已录制的视频将被保留。",
            L"卸载 BaiCut", MB_YESNO | MB_ICONQUESTION);
        if (r != IDYES) return 0;
    }

    if (!slash || _wcsicmp(slash + 1, L"Uninstall.exe") || InUseW(installDir)) {
        if (!g_silent) MessageBoxW(NULL,L"请先保存工程并退出 BaiCut，再从原安装目录卸载。",L"BaiCut",MB_ICONINFORMATION);
        return 1;
    }
    WCHAR file[MAX_PATH], registered[MAX_PATH];
    DWORD size=sizeof(registered);
    if (!g_isolated && (RegGetValueW(HKEY_CURRENT_USER, UNINSTALL_REG_KEY, L"InstallLocation",
            RRF_RT_REG_SZ, NULL, registered, &size) != ERROR_SUCCESS || _wcsicmp(registered,installDir))) return 1;
    if (!SafeTargetW(installDir,L"App\\BaiCut.exe",file) || GetFileAttributesW(file)==INVALID_FILE_ATTRIBUTES) return 1;
    for (size_t i = 0; i < ARRAYSIZE(payload); ++i)
        if (!SafeTargetW(installDir, payload[i], file)) return 1;
    for (size_t i = 0; i < ARRAYSIZE(payload); ++i) {
        if (!SafeTargetW(installDir, payload[i], file)) continue;
        DeleteFileW(file);
        WCHAR *cut;
        while ((cut = wcsrchr(file, L'\\')) && cut > file+wcslen(installDir)) {
            *cut=0;
            if (!RemoveDirectoryW(file)) break;
        }
    }
    if (!g_isolated) {
        WCHAR desk[MAX_PATH], programs[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_DESKTOPDIRECTORY, NULL, 0, desk))) {
            if (SafeTargetW(desk,L"BaiCut 录屏.lnk",file)) DeleteFileW(file);
            if (SafeTargetW(desk,L"BaiCut 剪辑台.lnk",file)) DeleteFileW(file);
        }
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_PROGRAMS, NULL, 0, programs))) {
            const WCHAR *links[]={L"BaiCut\\BaiCut 录屏.lnk",L"BaiCut\\BaiCut 剪辑台.lnk",L"BaiCut\\卸载 BaiCut.lnk"};
            for (size_t i=0;i<ARRAYSIZE(links);++i)
                if(SafeTargetW(programs,links[i],file)) DeleteFileW(file);
            if (SafeTargetW(programs,L"BaiCut",file)) RemoveDirectoryW(file);
        }
        RegDeleteKeyW(HKEY_CURRENT_USER, UNINSTALL_REG_KEY);
    }
    // Never recursively remove the target directory. Unrelated projects may live here.
    WCHAR tmp[MAX_PATH], retired[MAX_PATH];
    if (GetTempPathW(MAX_PATH, tmp) && GetTempFileNameW(tmp, L"BCT", 0, retired)) {
        MoveFileExW(selfPath, retired, MOVEFILE_REPLACE_EXISTING);
        DeleteFileW(retired);
    }
    RemoveDirectoryW(installDir);
    return 0;
}

typedef struct {
    WCHAR dir[MAX_PATH];
    BOOL mkDesktop;
    BOOL mkStartMenu;
    BOOL launch;
} InstallArgs;

static DWORD WINAPI InstallThread(LPVOID param) {
    InstallArgs *a = (InstallArgs *)param;
    WCHAR err[256] = {0};
    BOOL ok = PerformInstall(a->dir, a->mkDesktop, a->mkStartMenu, a->launch, err, 256);
    WCHAR *errCopy = ok ? NULL : _wcsdup(err);
    PostMessageW(g_wnd, WM_INSTALL_DONE, (WPARAM)ok, (LPARAM)errCopy);
    free(a);
    return 0;
}

static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
    case WM_CREATE: {
        g_fontTitle = CreateFontW(-S(20), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Microsoft YaHei UI");
        g_fontSub   = CreateFontW(-S(12), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Microsoft YaHei UI");
        g_fontUI    = CreateFontW(-S(13), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Microsoft YaHei UI");

        HWND hTitle = CreateWindowW(L"STATIC", L"安装 BaiCut  " APP_VERSION, WS_CHILD | WS_VISIBLE, S(26), S(20), S(468), S(32), hwnd, NULL, NULL, NULL);
        SendMessageW(hTitle, WM_SETFONT, (WPARAM)g_fontTitle, TRUE);
        HWND hSub = CreateWindowW(L"STATIC", L"轻量化 Windows 录屏与剪辑台（无需管理员权限，自动保留已有数据）", WS_CHILD | WS_VISIBLE, S(26), S(56), S(468), S(22), hwnd, NULL, NULL, NULL);
        SendMessageW(hSub, WM_SETFONT, (WPARAM)g_fontSub, TRUE);

        HWND hDirLbl = CreateWindowW(L"STATIC", L"安装位置：", WS_CHILD | WS_VISIBLE, S(26), S(92), S(120), S(22), hwnd, NULL, NULL, NULL);
        SendMessageW(hDirLbl, WM_SETFONT, (WPARAM)g_fontUI, TRUE);

        HWND hEdit = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", g_installDir, WS_CHILD | WS_VISIBLE | ES_AUTOHSCROLL, S(26), S(118), S(378), S(30), hwnd, (HMENU)IDC_PATH_EDIT, NULL, NULL);
        SendMessageW(hEdit, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        HWND hBrowse = CreateWindowW(L"BUTTON", L"浏览…", WS_CHILD | WS_VISIBLE, S(412), S(117), S(82), S(32), hwnd, (HMENU)IDC_BROWSE_BTN, NULL, NULL);
        SendMessageW(hBrowse, WM_SETFONT, (WPARAM)g_fontUI, TRUE);

        HWND hC1 = CreateWindowW(L"BUTTON", L"创建桌面快捷方式（录屏、剪辑台）", WS_CHILD | WS_VISIBLE | BS_AUTOCHECKBOX, S(26), S(164), S(380), S(24), hwnd, (HMENU)IDC_CHK_DESKTOP, NULL, NULL);
        SendMessageW(hC1, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        SendMessageW(hC1, BM_SETCHECK, BST_CHECKED, 0);

        HWND hC2 = CreateWindowW(L"BUTTON", L"创建开始菜单快捷方式", WS_CHILD | WS_VISIBLE | BS_AUTOCHECKBOX, S(26), S(192), S(380), S(24), hwnd, (HMENU)IDC_CHK_STARTMENU, NULL, NULL);
        SendMessageW(hC2, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        SendMessageW(hC2, BM_SETCHECK, BST_CHECKED, 0);

        HWND hC3 = CreateWindowW(L"BUTTON", L"安装完成后启动 BaiCut", WS_CHILD | WS_VISIBLE | BS_AUTOCHECKBOX, S(26), S(220), S(380), S(24), hwnd, (HMENU)IDC_CHK_LAUNCH, NULL, NULL);
        SendMessageW(hC3, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        SendMessageW(hC3, BM_SETCHECK, BST_CHECKED, 0);

        HWND hBar = CreateWindowExW(0, PROGRESS_CLASSW, NULL, WS_CHILD | WS_VISIBLE | PBS_SMOOTH, S(26), S(260), S(468), S(18), hwnd, (HMENU)IDC_PROGRESS, NULL, NULL);
        SendMessageW(hBar, PBM_SETRANGE, 0, MAKELPARAM(0, 100));

        HWND hStatus = CreateWindowW(L"STATIC", L"点击「立即安装」开始。", WS_CHILD | WS_VISIBLE, S(26), S(284), S(468), S(22), hwnd, (HMENU)IDC_STATUS, NULL, NULL);
        SendMessageW(hStatus, WM_SETFONT, (WPARAM)g_fontSub, TRUE);

        HWND hGo = CreateWindowW(L"BUTTON", L"立即安装", WS_CHILD | WS_VISIBLE | BS_DEFPUSHBUTTON, S(296), S(314), S(98), S(32), hwnd, (HMENU)IDC_INSTALL_BTN, NULL, NULL);
        SendMessageW(hGo, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        HWND hCancel = CreateWindowW(L"BUTTON", L"取消", WS_CHILD | WS_VISIBLE, S(404), S(314), S(90), S(32), hwnd, (HMENU)IDC_CANCEL_BTN, NULL, NULL);
        SendMessageW(hCancel, WM_SETFONT, (WPARAM)g_fontUI, TRUE);
        return 0;
    }
    case WM_CTLCOLORSTATIC: {
        HDC hdc = (HDC)wp;
        SetBkMode(hdc, TRANSPARENT);
        SetTextColor(hdc, RGB(28, 34, 46));
        return (LRESULT)GetSysColorBrush(COLOR_WINDOW);
    }
    case WM_COMMAND:
        switch (LOWORD(wp)) {
        case IDC_BROWSE_BTN: {
            BROWSEINFOW bi;
            ZeroMemory(&bi, sizeof(bi));
            bi.hwndOwner = hwnd;
            bi.lpszTitle = L"选择 BaiCut 安装目录";
            bi.ulFlags = BIF_NEWDIALOGSTYLE | BIF_RETURNONLYFSDIRS;
            PIDLIST_ABSOLUTE pidl = SHBrowseForFolderW(&bi);
            if (pidl) {
                WCHAR chosen[MAX_PATH];
                if (SHGetPathFromIDListW(pidl, chosen)) {
                    WCHAR full[MAX_PATH];
                    size_t n = wcslen(chosen);
                    if (n >= 6 && _wcsicmp(chosen + n - 6, L"BaiCut") == 0) wcsncpy(full, chosen, MAX_PATH - 1);
                    else PathJoinW(full, MAX_PATH, chosen, L"BaiCut");
                    SetDlgItemTextW(hwnd, IDC_PATH_EDIT, full);
                }
                CoTaskMemFree(pidl);
            }
            return 0;
        }
        case IDC_INSTALL_BTN: {
            if (g_installing) return 0;
            InstallArgs *a = (InstallArgs *)calloc(1, sizeof(InstallArgs));
            GetDlgItemTextW(hwnd, IDC_PATH_EDIT, a->dir, MAX_PATH);
            if (wcslen(a->dir) < 3) {
                free(a);
                MessageBoxW(hwnd, L"请选择有效的安装目录。", L"BaiCut 安装程序", MB_ICONWARNING);
                return 0;
            }
            a->mkDesktop   = (SendDlgItemMessageW(hwnd, IDC_CHK_DESKTOP, BM_GETCHECK, 0, 0) == BST_CHECKED);
            a->mkStartMenu = (SendDlgItemMessageW(hwnd, IDC_CHK_STARTMENU, BM_GETCHECK, 0, 0) == BST_CHECKED);
            a->launch      = (SendDlgItemMessageW(hwnd, IDC_CHK_LAUNCH, BM_GETCHECK, 0, 0) == BST_CHECKED);
            g_installing = TRUE;
            EnableWindow(GetDlgItem(hwnd, IDC_INSTALL_BTN), FALSE);
            EnableWindow(GetDlgItem(hwnd, IDC_CANCEL_BTN), FALSE);
            EnableWindow(GetDlgItem(hwnd, IDC_BROWSE_BTN), FALSE);
            EnableWindow(GetDlgItem(hwnd, IDC_PATH_EDIT), FALSE);
            HANDLE th = CreateThread(NULL, 0, InstallThread, a, 0, NULL);
            if (th) CloseHandle(th);
            return 0;
        }
        case IDC_CANCEL_BTN:
            if (!g_installing) DestroyWindow(hwnd);
            return 0;
        }
        break;
    case WM_INSTALL_STATUS: {
        WCHAR *s = (WCHAR *)lp;
        SendDlgItemMessageW(hwnd, IDC_PROGRESS, PBM_SETPOS, wp, 0);
        if (s) { SetDlgItemTextW(hwnd, IDC_STATUS, s); free(s); }
        return 0;
    }
    case WM_INSTALL_DONE: {
        g_installing = FALSE;
        WCHAR *err = (WCHAR *)lp;
        if (wp) {
            DestroyWindow(hwnd);
        } else {
            MessageBoxW(hwnd, err ? err : L"安装失败。", L"BaiCut 安装程序", MB_ICONERROR);
            EnableWindow(GetDlgItem(hwnd, IDC_INSTALL_BTN), TRUE);
            EnableWindow(GetDlgItem(hwnd, IDC_CANCEL_BTN), TRUE);
            EnableWindow(GetDlgItem(hwnd, IDC_BROWSE_BTN), TRUE);
            EnableWindow(GetDlgItem(hwnd, IDC_PATH_EDIT), TRUE);
            SetDlgItemTextW(hwnd, IDC_STATUS, L"安装未完成，请重试。");
        }
        if (err) free(err);
        return 0;
    }
    case WM_CLOSE:
        if (!g_installing) DestroyWindow(hwnd);
        return 0;
    case WM_DESTROY:
        if (g_fontTitle) DeleteObject(g_fontTitle);
        if (g_fontSub) DeleteObject(g_fontSub);
        if (g_fontUI) DeleteObject(g_fontUI);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

static void ParseArgs(LPWSTR cmdLine) {
    int argc = 0;
    LPWSTR *argv = CommandLineToArgvW(cmdLine, &argc);
    if (!argv) return;
    for (int i = 0; i < argc; i++) {
        if (_wcsicmp(argv[i], L"/S") == 0) g_silent = TRUE;
        else if (_wcsicmp(argv[i], L"/UNINSTALL") == 0) g_uninstall = TRUE;
        else if (_wcsicmp(argv[i], L"/NODESKTOP") == 0) g_noDesktop = TRUE;
        else if (_wcsicmp(argv[i], L"/NOSTART") == 0) g_noStart = TRUE;
        else if (_wcsicmp(argv[i], L"/ISOLATED") == 0) g_isolated = TRUE;
        else if (_wcsnicmp(argv[i], L"/FROMAPP=", 9) == 0 && wcstoul(argv[i]+9, NULL, 10)) g_fromApp = TRUE;
        else if (_wcsicmp(argv[i], L"/NOSTARTMENU") == 0) g_noStartMenu = TRUE;
        else if (_wcsnicmp(argv[i], L"/DIR=", 5) == 0) {
            wcsncpy(g_installDir, argv[i] + 5, MAX_PATH - 1);
            g_installDir[MAX_PATH - 1] = 0;
        }
    }
    LocalFree(argv);
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, LPWSTR lpCmdLine, int nShow) {
    (void)hPrev; (void)nShow;
    ParseArgs(lpCmdLine);
    if (g_isolated) g_noDesktop = g_noStart = g_noStartMenu = TRUE;
    if (g_uninstall) return PerformUninstall();

    if (g_installDir[0] == 0) {
        WCHAR localApp[MAX_PATH];
        if (SUCCEEDED(SHGetFolderPathW(NULL, CSIDL_LOCAL_APPDATA, NULL, 0, localApp))) {
            PathJoinW(g_installDir, MAX_PATH, localApp, L"Programs\\BaiCut");
        } else {
            wcscpy(g_installDir, L"C:\\BaiCut");
        }
    }

    if (g_silent) {
        WCHAR err[256] = {0};
        BOOL installed = PerformInstall(g_installDir, !g_noDesktop, !g_noStartMenu, !g_noStart, err, 256);
        if (!installed && g_fromApp) RecordOutcomeW(TRUE);
        return installed ? 0 : 1;
    }

    INITCOMMONCONTROLSEX icc = { sizeof(icc), ICC_PROGRESS_CLASS };
    InitCommonControlsEx(&icc);
    CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);

    WNDCLASSEXW wc;
    ZeroMemory(&wc, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.hIcon = LoadIconW(hInst, MAKEINTRESOURCEW(1));
    wc.hIconSm = (HICON)LoadImageW(hInst, MAKEINTRESOURCEW(1), IMAGE_ICON,
                                   GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_SHARED);
    wc.hCursor = LoadCursorW(NULL, IDC_ARROW);
    wc.hbrBackground = GetSysColorBrush(COLOR_WINDOW);
    wc.lpszClassName = L"BaiCutSetupClass";
    RegisterClassExW(&wc);

    HDC screenDc = GetDC(NULL);
    if (screenDc) {
        g_dpi = (UINT)GetDeviceCaps(screenDc, LOGPIXELSY);
        ReleaseDC(NULL, screenDc);
    }
    if (g_dpi < 96) g_dpi = 96;

    DWORD winStyle = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    RECT rc = { 0, 0, S(520), S(356) };
    typedef BOOL (WINAPI *PFN_AdjustWindowRectExForDpi)(LPRECT, DWORD, BOOL, DWORD, UINT);
    HMODULE hUser32 = GetModuleHandleW(L"user32.dll");
    PFN_AdjustWindowRectExForDpi pAdjustForDpi = hUser32
        ? (PFN_AdjustWindowRectExForDpi)(void *)GetProcAddress(hUser32, "AdjustWindowRectExForDpi")
        : NULL;
    if (pAdjustForDpi) {
        pAdjustForDpi(&rc, winStyle, FALSE, 0, g_dpi);
    } else {
        AdjustWindowRectEx(&rc, winStyle, FALSE, 0);
    }

    int winW = rc.right - rc.left;
    int winH = rc.bottom - rc.top;
    int sx = GetSystemMetrics(SM_CXSCREEN), sy = GetSystemMetrics(SM_CYSCREEN);
    g_wnd = CreateWindowExW(0, L"BaiCutSetupClass", L"BaiCut 安装程序",
        winStyle,
        (sx - winW) / 2, (sy - winH) / 2, winW, winH,
        NULL, NULL, hInst, NULL);
    ShowWindow(g_wnd, SW_SHOW);
    UpdateWindow(g_wnd);

    MSG m;
    while (GetMessageW(&m, NULL, 0, 0)) {
        TranslateMessage(&m);
        DispatchMessageW(&m);
    }
    CoUninitialize();
    return 0;
}
