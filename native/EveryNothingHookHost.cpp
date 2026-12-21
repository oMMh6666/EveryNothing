// EveryNothing HookHost?32/64 ??????
// ??? C/C++ ???? Windows SDK ?????? /NODEFAULTLIB ???
// ??????? C# ??????????????? WH_CALLWNDPROC ???
// ? EveryNothingHook{32|64}.dll ???????????? DLL ?????????
#define WIN32_LEAN_AND_MEAN

typedef unsigned char BYTE;
typedef unsigned short WORD;
typedef unsigned long DWORD;
typedef unsigned int UINT;
typedef int LONG;
typedef long HRESULT;
typedef int BOOL;
typedef void* HANDLE;
typedef void* HWND;
typedef void* HINSTANCE;
typedef void* HICON;
typedef void* HCURSOR;
typedef void* HBRUSH;
typedef void* HMENU;
typedef void* HHOOK;
typedef void* HMODULE;
typedef void* LPVOID;
typedef const void* LPCVOID;
typedef wchar_t* LPWSTR;
typedef const wchar_t* LPCWSTR;
typedef const char* LPCSTR;
typedef WORD ATOM;
typedef DWORD* LPDWORD;
typedef void* HLOCAL;
#define CALLBACK __stdcall
typedef LPVOID (CALLBACK *FARPROC)(void);

#ifdef _WIN64
typedef unsigned __int64 UINT_PTR;
typedef __int64 LONG_PTR;
typedef LONG_PTR LRESULT;
typedef UINT_PTR WPARAM;
typedef LONG_PTR LPARAM;
typedef LONG_PTR DWORD_PTR;
#else
typedef unsigned int UINT_PTR;
typedef int LONG_PTR;
typedef LONG_PTR LRESULT;
typedef UINT_PTR WPARAM;
typedef LONG_PTR LPARAM;
typedef LONG_PTR DWORD_PTR;
#endif

#define CALLBACK __stdcall
#define WINAPI __stdcall
#define TRUE 1
#define FALSE 0
#define NULL 0
#define MAX_PATH 260
#define EN_SHARED_SIZE 65536

#define EN_HOST_CMD_HOOK_DIALOG 10
#define EN_HOST_CMD_SHUTDOWN    11
#define EN_HOST_CMD_PING        12
#define EN_HOST_QUIT_PRIVATE    (0x8000 + 0x51)

#define SYNCHRONIZE 0x00100000
#define WH_CALLWNDPROC 4
#define SMTO_BLOCK 0x0001
#define SMTO_ABORTIFHUNG 0x0002
#define FILE_MAP_ALL_ACCESS 0xF001F
#define INFINITE 0xFFFFFFFF

#pragma pack(push, 4)
struct EnHookShared
{
    volatile LONG ready32;
    volatile LONG hostHwnd32;
    volatile LONG ready64;
    volatile LONG hostHwnd64;
    volatile LONG targetHwnd;
    volatile LONG cmd;
    volatile LONG result;
    volatile LONG dataLen;
    volatile LONG extra;
    LONG pad[7];
    BYTE data[EN_SHARED_SIZE - 64];
};
#pragma pack(pop)

struct WNDCLASSEXW
{
    UINT cbSize;
    UINT style;
    LRESULT (CALLBACK *lpfnWndProc)(HWND, UINT, WPARAM, LPARAM);
    int cbClsExtra;
    int cbWndExtra;
    HINSTANCE hInstance;
    HICON hIcon;
    HCURSOR hCursor;
    HBRUSH hbrBackground;
    LPCWSTR lpszMenuName;
    LPCWSTR lpszClassName;
    HICON hIconSm;
};
struct MSG
{
    HWND hwnd;
    UINT message;
    WPARAM wParam;
    LPARAM lParam;
    DWORD time;
    LONG ptX;
    LONG ptY;
    DWORD lPrivate;
};

typedef LRESULT (CALLBACK *HOOKPROC)(int, WPARAM, LPARAM);
typedef LRESULT (CALLBACK *WNDPROC)(HWND, UINT, WPARAM, LPARAM);
typedef DWORD (WINAPI *LPTHREAD_START_ROUTINE)(LPVOID);

extern "C" {
__declspec(dllimport) HANDLE WINAPI OpenFileMappingW(DWORD dwDesiredAccess, BOOL bInheritHandle, LPCWSTR lpName);
__declspec(dllimport) LPVOID WINAPI MapViewOfFile(HANDLE hFileMappingObject, DWORD dwDesiredAccess, DWORD dwFileOffsetHigh, DWORD dwFileOffsetLow, UINT_PTR dwNumberOfBytesToMap);
__declspec(dllimport) BOOL WINAPI UnmapViewOfFile(LPCVOID lpBaseAddress);
__declspec(dllimport) BOOL WINAPI CloseHandle(HANDLE hObject);
__declspec(dllimport) DWORD WINAPI GetLastError(void);
__declspec(dllimport) HMODULE WINAPI LoadLibraryW(LPCWSTR lpLibFileName);
__declspec(dllimport) FARPROC WINAPI GetProcAddress(HMODULE hModule, LPCSTR lpProcName);
__declspec(dllimport) DWORD WINAPI GetModuleFileNameW(HMODULE hModule, LPWSTR lpFilename, DWORD nSize);
__declspec(dllimport) HMODULE WINAPI GetModuleHandleW(LPCWSTR lpModuleName);
__declspec(dllimport) ATOM WINAPI GlobalAddAtomW(LPCWSTR lpString);
__declspec(dllimport) ATOM WINAPI GlobalDeleteAtom(ATOM nAtom);
__declspec(dllimport) HLOCAL WINAPI LocalFree(HLOCAL hMem);
__declspec(dllimport) LPWSTR* WINAPI CommandLineToArgvW(LPCWSTR lpCmdLine, int* pNumArgs);
__declspec(dllimport) HANDLE WINAPI GetProcessHeap(void);
__declspec(dllimport) LPVOID WINAPI HeapAlloc(HANDLE hHeap, DWORD dwFlags, UINT_PTR dwBytes);
__declspec(dllimport) BOOL WINAPI HeapFree(HANDLE hHeap, DWORD dwFlags, LPVOID lpMem);
__declspec(dllimport) HANDLE WINAPI OpenProcess(DWORD dwDesiredAccess, BOOL bInheritHandle, DWORD dwProcessId);
__declspec(dllimport) DWORD WINAPI WaitForSingleObject(HANDLE hHandle, DWORD dwMilliseconds);
__declspec(dllimport) HANDLE WINAPI CreateThread(LPVOID lpThreadAttributes, UINT_PTR dwStackSize, LPTHREAD_START_ROUTINE lpStartAddress, LPVOID lpParameter, DWORD dwCreationFlags, LPDWORD lpThreadId);
__declspec(dllimport) void WINAPI ExitProcess(UINT uExitCode);
__declspec(dllimport) LPCWSTR WINAPI GetCommandLineW(void);

__declspec(dllimport) UINT WINAPI RegisterWindowMessageW(LPCWSTR lpString);
__declspec(dllimport) HHOOK WINAPI SetWindowsHookExW(int idHook, HOOKPROC lpfn, HMODULE hMod, DWORD dwThreadId);
__declspec(dllimport) BOOL WINAPI UnhookWindowsHookEx(HHOOK hhk);
__declspec(dllimport) BOOL WINAPI SendMessageTimeoutW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam, UINT fuFlags, UINT uTimeout, DWORD_PTR* lpdwResult);
__declspec(dllimport) DWORD WINAPI GetWindowThreadProcessId(HWND hWnd, LPDWORD lpdwProcessId);
__declspec(dllimport) BOOL WINAPI IsWindow(HWND hWnd);
__declspec(dllimport) ATOM WINAPI RegisterClassExW(const WNDCLASSEXW* lpwcx);
__declspec(dllimport) HWND WINAPI CreateWindowExW(DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle, int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam);
__declspec(dllimport) LRESULT WINAPI DefWindowProcW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam);
__declspec(dllimport) BOOL WINAPI GetMessageW(MSG* lpMsg, HWND hWnd, UINT wMsgFilterMin, UINT wMsgFilterMax);
__declspec(dllimport) BOOL WINAPI TranslateMessage(const MSG* lpMsg);
__declspec(dllimport) LRESULT WINAPI DispatchMessageW(const MSG* lpMsg);
__declspec(dllimport) void WINAPI PostQuitMessage(int nExitCode);
__declspec(dllimport) BOOL WINAPI DestroyWindow(HWND hWnd);
__declspec(dllimport) BOOL WINAPI PostMessageW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam);
}

static HINSTANCE g_hinst = NULL;
static HMODULE g_dll = NULL;
static EnHookShared* g_sh = NULL;
static wchar_t g_mapName[256] = { 0 };
static UINT g_hostMsg = 0;
static UINT g_installMsg = 0;
static HOOKPROC g_installProc = NULL;
static const wchar_t* kHostClass = L"EveryNothingHookHostWnd";

static int en_wcslen(const wchar_t* s)
{
    int n = 0;
    if (!s) return 0;
    while (s[n]) ++n;
    return n;
}

static void en_wcscpy_s(wchar_t* dst, int cch, const wchar_t* src)
{
    int i = 0;
    if (!dst || cch <= 0) return;
    if (src)
    {
        while (src[i] && i < cch - 1) { dst[i] = src[i]; ++i; }
    }
    dst[i] = 0;
}

static void en_wcscat_s(wchar_t* dst, int cch, const wchar_t* src)
{
    int n = en_wcslen(dst);
    int i = 0;
    if (!dst || !src || cch <= 0 || n >= cch - 1) return;
    while (src[i] && n < cch - 1) { dst[n++] = src[i++]; }
    dst[n] = 0;
}

static int en_wtoi(const wchar_t* s)
{
    int v = 0;
    if (!s) return 0;
    while (*s == L' ' || *s == L'\t') ++s;
    while (*s >= L'0' && *s <= L'9') { v = v * 10 + (int)(*s - L'0'); ++s; }
    return v;
}

static void en_zero(void* p, int bytes)
{
    volatile BYTE* b = (volatile BYTE*)p;
    for (int i = 0; i < bytes; ++i) b[i] = 0;
}

static void HandleHostCommand()
{
    if (!g_sh) return;
    LONG cmd = g_sh->cmd;
    if (cmd == EN_HOST_CMD_PING)
    {
        g_sh->result = 1;
        g_sh->cmd = 0;
        return;
    }
    if (cmd == EN_HOST_CMD_SHUTDOWN)
    {
        g_sh->result = 1;
        g_sh->cmd = 0;
        PostQuitMessage(0);
        return;
    }
    if (cmd == EN_HOST_CMD_HOOK_DIALOG)
    {
        g_sh->result = 0;
        g_sh->extra = 0;
        HWND target = (HWND)(UINT_PTR)g_sh->targetHwnd;
        if (!target || !IsWindow(target))
        {
            g_sh->result = -1;
            g_sh->cmd = 0;
            return;
        }
        DWORD tid = GetWindowThreadProcessId(target, NULL);
        if (!tid)
        {
            g_sh->result = -2;
            g_sh->extra = (LONG)GetLastError();
            g_sh->cmd = 0;
            return;
        }
        if (!g_dll || !g_installProc)
        {
            g_sh->result = -3;
            g_sh->cmd = 0;
            return;
        }
        ATOM atom = GlobalAddAtomW(g_mapName);
        HHOOK hk = SetWindowsHookExW(WH_CALLWNDPROC, g_installProc, g_dll, tid);
        if (!hk)
        {
            DWORD err = GetLastError();
            if (atom) GlobalDeleteAtom(atom);
            g_sh->result = -4;
            g_sh->extra = (LONG)err;
            g_sh->cmd = 0;
            return;
        }
        DWORD_PTR out = 0;
        BOOL ok = SendMessageTimeoutW(target, g_installMsg, 0, (LPARAM)atom,
            SMTO_ABORTIFHUNG | SMTO_BLOCK, 2500, &out);
        DWORD err = GetLastError();
        UnhookWindowsHookEx(hk);
        if (atom) GlobalDeleteAtom(atom);
        if (!ok)
        {
            g_sh->result = -5;
            g_sh->extra = (LONG)err;
        }
        // ??? DLL ?????? result ??? 1??? 0 ???????
        g_sh->cmd = 0;
        return;
    }
    g_sh->result = -99;
    g_sh->cmd = 0;
}

static LRESULT CALLBACK HostWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    if (g_hostMsg != 0 && msg == g_hostMsg)
    {
        HandleHostCommand();
        return 1;
    }
    if (msg == EN_HOST_QUIT_PRIVATE)
    {
        DestroyWindow(hwnd);
        PostQuitMessage(0);
        return 0;
    }
    if (msg == 0x0002 /*WM_DESTROY*/)
    {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

static void WriteSharedValues(HWND hwnd)
{
    if (!g_sh) return;
    LONG hv = (LONG)(UINT_PTR)hwnd;
#ifdef _WIN64
    g_sh->hostHwnd64 = hv;
    g_sh->ready64 = 1;
#else
    g_sh->hostHwnd32 = hv;
    g_sh->ready32 = 1;
#endif
}

struct ParentWaitData { HANDLE parent; HWND hwnd; };

static DWORD WINAPI ParentWaitThread(LPVOID lp)
{
    ParentWaitData* d = (ParentWaitData*)lp;
    if (d && d->parent)
    {
        WaitForSingleObject(d->parent, INFINITE);
        if (d->hwnd && IsWindow(d->hwnd))
            PostMessageW(d->hwnd, EN_HOST_QUIT_PRIVATE, 0, 0);
    }
    if (d)
    {
        if (d->parent) CloseHandle(d->parent);
        HeapFree(GetProcessHeap(), 0, d);
    }
    return 0;
}

static bool BuildHookDllPath(wchar_t* out, int cch)
{
    wchar_t exe[MAX_PATH];
    DWORD n = GetModuleFileNameW(NULL, exe, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) return false;
    en_wcscpy_s(out, cch, exe);
    wchar_t* slash = NULL;
    for (int i = 0; out[i]; ++i)
        if (out[i] == L'\\') slash = &out[i];
    if (!slash) return false;
    *(slash + 1) = 0;
#ifdef _WIN64
    en_wcscat_s(out, cch, L"EveryNothingHook64.dll");
#else
    en_wcscat_s(out, cch, L"EveryNothingHook32.dll");
#endif
    return true;
}

static int RunHost()
{
    g_hinst = GetModuleHandleW(NULL);
    g_hostMsg = RegisterWindowMessageW(L"EveryNothingHookHostMessage_v1");
    g_installMsg = RegisterWindowMessageW(L"EveryNothingHookInstall_v1");
    if (g_hostMsg == 0) return 1;

    // args: <mappingName> [parentPid]
    DWORD parentPid = 0;
    const wchar_t* p = GetCommandLineW();
    if (p)
    {
        if (*p == L'"')
        {
            ++p;
            while (*p && *p != L'"') ++p;
            if (*p == L'"') ++p;
        }
        else
        {
            while (*p && *p != L' ' && *p != L'\t') ++p;
        }
        while (*p == L' ' || *p == L'\t') ++p;
        int n = 0;
        if (*p == L'"')
        {
            ++p;
            while (*p && *p != L'"' && n < 255) g_mapName[n++] = *p++;
            if (*p == L'"') ++p;
        }
        else
        {
            while (*p && *p != L' ' && *p != L'\t' && n < 255) g_mapName[n++] = *p++;
        }
        g_mapName[n] = 0;
        while (*p == L' ' || *p == L'\t') ++p;
        parentPid = (DWORD)en_wtoi(p);
    }
    if (!g_mapName[0]) en_wcscpy_s(g_mapName, 256, L"Local\\EveryNothingHookMem_v1");

    HANDLE hm = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, g_mapName);
    if (!hm) return 2;
    g_sh = (EnHookShared*)MapViewOfFile(hm, FILE_MAP_ALL_ACCESS, 0, 0, EN_SHARED_SIZE);
    if (!g_sh) { CloseHandle(hm); return 3; }

    wchar_t dllPath[MAX_PATH];
    if (BuildHookDllPath(dllPath, MAX_PATH))
    {
        g_dll = LoadLibraryW(dllPath);
        if (g_dll)
        {
#ifdef _WIN64
            g_installProc = (HOOKPROC)GetProcAddress(g_dll, "EnInstallHookProc");
#else
            g_installProc = (HOOKPROC)GetProcAddress(g_dll, "_EnInstallHookProc@12");
            if (!g_installProc)
                g_installProc = (HOOKPROC)GetProcAddress(g_dll, "EnInstallHookProc");
#endif
        }
    }

    WNDCLASSEXW wc;
    en_zero(&wc, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = HostWndProc;
    wc.hInstance = g_hinst;
    wc.lpszClassName = kHostClass;
    if (!RegisterClassExW(&wc)) { UnmapViewOfFile(g_sh); CloseHandle(hm); return 4; }

    HWND hwnd = CreateWindowExW(0, kHostClass, L"EveryNothingHookHost",
        0, 0, 0, 0, 0, NULL, NULL, g_hinst, NULL);
    if (!hwnd) { UnmapViewOfFile(g_sh); CloseHandle(hm); return 5; }

    WriteSharedValues(hwnd);

    if (parentPid)
    {
        HANDLE hp = OpenProcess(SYNCHRONIZE, FALSE, parentPid);
        if (hp)
        {
            ParentWaitData* pd = (ParentWaitData*)HeapAlloc(GetProcessHeap(), 8 /*HEAP_ZERO_MEMORY*/, sizeof(ParentWaitData));
            if (pd)
            {
                pd->parent = hp;
                pd->hwnd = hwnd;
                HANDLE th = CreateThread(NULL, 0, ParentWaitThread, pd, 0, NULL);
                if (th) CloseHandle(th);
                else { CloseHandle(hp); HeapFree(GetProcessHeap(), 0, pd); }
            }
            else CloseHandle(hp);
        }
    }

    MSG msg;
    while (GetMessageW(&msg, NULL, 0, 0) > 0)
    {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    if (g_sh) UnmapViewOfFile(g_sh);
    CloseHandle(hm);
    return 0;
}

extern "C" void WINAPI HostEntry(void)
{
    ExitProcess((UINT)RunHost());
}


