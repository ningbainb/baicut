// Tiny native Windows GUI launcher for BaiCut.Editor.exe.
// Replaces copying the full BaiCut.exe + BaiCut.pri (~2.3 MB uncompressed).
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

static WCHAR g_self[1024];
static WCHAR g_cmd[2048];

void __stdcall wWinMainCRTStartup(void)
{
    DWORD len = GetModuleFileNameW(NULL, g_self, 1024);
    if (len == 0 || len >= 1024) {
        ExitProcess(1);
    }

    // Trim filename to keep directory with trailing backslash.
    DWORD slash = 0;
    for (DWORD i = 0; i < len; i++) {
        if (g_self[i] == L'\\' || g_self[i] == L'/') slash = i + 1;
    }
    g_self[slash] = 0;

    size_t pos = 0;
    g_cmd[0] = 0;
    AppendStr(g_cmd, 2048, &pos, L"\"");
    AppendStr(g_cmd, 2048, &pos, g_self);
    AppendStr(g_cmd, 2048, &pos, L"BaiCut.exe\" --editor");

    const WCHAR *rest = SkipFirstArg(GetCommandLineW());
    if (rest && *rest) {
        AppendStr(g_cmd, 2048, &pos, L" ");
        AppendStr(g_cmd, 2048, &pos, rest);
    }

    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    for (size_t i = 0; i < sizeof(si); i++) ((unsigned char *)&si)[i] = 0;
    for (size_t i = 0; i < sizeof(pi); i++) ((unsigned char *)&pi)[i] = 0;
    si.cb = sizeof(si);

    if (!CreateProcessW(NULL, g_cmd, NULL, NULL, FALSE, 0, NULL, g_self[0] ? g_self : NULL, &si, &pi)) {
        ExitProcess(GetLastError());
    }
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    ExitProcess(0);
}
