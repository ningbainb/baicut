// Two native, relocatable shortcuts to the same WinUI runtime. No extraction at startup.
// Compiled with /nodefaultlib /entry:wWinMainCRTStartup /subsystem:windows.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

static void AppendStr(WCHAR *dst, size_t cap, size_t *pos, const WCHAR *src)
{
    while (*src && *pos + 1 < cap) {
        dst[(*pos)++] = *src++;
    }
    dst[*pos] = 0;
}

static const WCHAR *SkipFirstArg(const WCHAR *cmd)
{
    if (!cmd) return L"";
    if (*cmd == L'"') {
        cmd++;
        while (*cmd && *cmd != L'"') cmd++;
        if (*cmd == L'"') cmd++;
    } else {
        while (*cmd && *cmd != L' ' && *cmd != L'\t') cmd++;
    }
    while (*cmd == L' ' || *cmd == L'\t') cmd++;
    return cmd;
}

#define CAP 32768
static WCHAR g_self[CAP];
static WCHAR g_cmd[CAP];

void __stdcall wWinMainCRTStartup(void)
{
    DWORD len = GetModuleFileNameW(NULL, g_self, CAP);
    if (!len || len >= CAP) ExitProcess(ERROR_BAD_PATHNAME);
    DWORD slash = len;
    while (slash && g_self[slash - 1] != L'\\' && g_self[slash - 1] != L'/') --slash;
    // A period before "Editor" distinguishes the second entry point.
    const WCHAR *name = L"BaiCut.Editor.exe";
    DWORD i = slash;
    while (i < len && *name && (g_self[i] | 32) == (*name | 32)) { ++i; ++name; }
    BOOL editor = i == len && !*name;
    g_self[slash] = 0;
    size_t pathLen = slash;
    AppendStr(g_self, CAP, &pathLen, L"App\\BaiCut.exe");
    size_t pos = 0;
    AppendStr(g_cmd, CAP, &pos, L"\"");
    AppendStr(g_cmd, CAP, &pos, g_self);
    AppendStr(g_cmd, CAP, &pos, editor ? L"\" --editor" : L"\"");
    const WCHAR *rest = SkipFirstArg(GetCommandLineW());
    if (rest && *rest) {
        AppendStr(g_cmd, CAP, &pos, L" ");
        AppendStr(g_cmd, CAP, &pos, rest);
    }
    if (pos >= CAP-1) ExitProcess(ERROR_FILENAME_EXCED_RANGE);

    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    for (size_t i = 0; i < sizeof(si); i++) ((unsigned char *)&si)[i] = 0;
    for (size_t i = 0; i < sizeof(pi); i++) ((unsigned char *)&pi)[i] = 0;
    si.cb = sizeof(si);

    if (!CreateProcessW(g_self, g_cmd, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi)) {
        ExitProcess(GetLastError());
    }
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    ExitProcess(0);
}
