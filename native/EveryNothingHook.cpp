// EveryNothing ?? Hook DLL?32/64 ??????
// ??? C/C++ ???? Windows SDK ?????????? Win32/COM ????? /NODEFAULTLIB ???
// ????????????????????????????
// SHELLDLL_DefView + WM_USER+7 (WM_GETISHELLBROWSER) ?? IShellBrowser*?
// ??? IShellBrowser::BrowseObject ???????????????????
#define WIN32_LEAN_AND_MEAN

typedef unsigned char BYTE;
typedef unsigned short WORD;
typedef unsigned long DWORD;
typedef unsigned int UINT;
typedef int LONG;
typedef long HRESULT;
typedef unsigned long ULONG;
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
typedef void* HLOCAL;
typedef void* LPVOID;
typedef const void* LPCVOID;
typedef wchar_t* LPWSTR;
typedef const wchar_t* LPCWSTR;
typedef WORD ATOM;
typedef DWORD* LPDWORD;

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
#define STDMETHODCALLTYPE __stdcall
#define TRUE 1
#define FALSE 0
#define NULL 0
#define DLL_PROCESS_ATTACH 1
#define DLL_PROCESS_DETACH 0
#define MAX_PATH 260

// ---- Win32 ?? ----
#define WM_NCDESTROY 0x0082
#define WM_USER 0x0400
#define WM_GETISHELLBROWSER (WM_USER + 7)
#define WH_GETMESSAGE 3
#define WH_CALLWNDPROC 4
#define HC_ACTION 0
#define SMTO_BLOCK 0x0001
#define SMTO_ABORTIFHUNG 0x0002
#define FILE_MAP_ALL_ACCESS 0xF001F
#define GW_CHILD 5
#define GW_HWNDNEXT 2
#define GW_HWNDFIRST 0
#define ERROR_ALREADY_EXISTS 183
#define SBSP_SAMEBROWSER 0x0001

// ????? C# NativeHookBridge ?????
#define EN_CMD_NONE          0
#define EN_CMD_PING          1
#define EN_CMD_NAVIGATE      2
#define EN_CMD_SET_FILENAME  3

// ????0 ????????????
#define EN_OK                       0
#define EN_ERR_SHARED_NULL         -1
#define EN_ERR_UNKNOWN_CMD         -2
#define EN_ERR_VIEW_NOT_FOUND       10
#define EN_ERR_BROWSER_NULL         11
#define EN_ERR_PARSE_PIDL           12
#define EN_ERR_BROWSE_FAILED        13
#define EN_ERR_EDIT_NOT_FOUND       20
#define EN_ERR_SETTEXT_FAILED       21
#define EN_ERR_READBACK_MISMATCH    22

// ---- ??? ----
struct POINT { LONG x; LONG y; };
struct MSG
{
    HWND hwnd;
    UINT message;
    WPARAM wParam;
    LPARAM lParam;
    DWORD time;
    POINT pt;
    DWORD lPrivate;
};
struct CWPSTRUCT
{
    LPARAM lParam;
    WPARAM wParam;
    UINT message;
    HWND hwnd;
};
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

typedef LRESULT (CALLBACK *WNDPROC)(HWND, UINT, WPARAM, LPARAM);
typedef LRESULT (CALLBACK *HOOKPROC)(int, WPARAM, LPARAM);
typedef LRESULT (CALLBACK *SUBCLASSPROC)(HWND, UINT, WPARAM, LPARAM, UINT_PTR, DWORD_PTR);
typedef BOOL (CALLBACK *ENUMCHILDPROC)(HWND, LPARAM);
typedef DWORD (WINAPI *LPTHREAD_START_ROUTINE)(LPVOID);

#pragma pack(push, 4)
struct EnHookShared
{
    volatile LONG ready32;     // 0
    volatile LONG hostHwnd32;  // 4
    volatile LONG ready64;     // 8
    volatile LONG hostHwnd64;  // 12
    volatile LONG targetHwnd;  // 16
    volatile LONG cmd;         // 20
    volatile LONG result;      // 24
    volatile LONG dataLen;     // 28
    volatile LONG extra;       // 32 (HRESULT / GetLastError)
    LONG pad[7];               // 36..63
    BYTE data[65536 - 64];     // 64
};
#pragma pack(pop)

#define EN_SHARED_SIZE 65536
#define EN_MAX_CTXS 64

// ---- Win32 API ???? ----
extern "C" {
__declspec(dllimport) DWORD WINAPI GetCurrentThreadId(void);
__declspec(dllimport) DWORD WINAPI GetLastError(void);
__declspec(dllimport) DWORD WINAPI GetCurrentProcessId(void);
__declspec(dllimport) HANDLE WINAPI OpenFileMappingW(DWORD dwDesiredAccess, BOOL bInheritHandle, LPCWSTR lpName);
__declspec(dllimport) LPVOID WINAPI MapViewOfFile(HANDLE hFileMappingObject, DWORD dwDesiredAccess, DWORD dwFileOffsetHigh, DWORD dwFileOffsetLow, UINT_PTR dwNumberOfBytesToMap);
__declspec(dllimport) BOOL WINAPI UnmapViewOfFile(LPCVOID lpBaseAddress);
__declspec(dllimport) BOOL WINAPI CloseHandle(HANDLE hObject);
__declspec(dllimport) HANDLE WINAPI GetProcessHeap(void);
__declspec(dllimport) LPVOID WINAPI HeapAlloc(HANDLE hHeap, DWORD dwFlags, UINT_PTR dwBytes);
__declspec(dllimport) BOOL WINAPI HeapFree(HANDLE hHeap, DWORD dwFlags, LPVOID lpMem);
__declspec(dllimport) DWORD WINAPI GetModuleFileNameW(HMODULE hModule, LPWSTR lpFilename, DWORD nSize);
__declspec(dllimport) DWORD WINAPI WaitForSingleObject(HANDLE hHandle, DWORD dwMilliseconds);
__declspec(dllimport) HANDLE WINAPI OpenProcess(DWORD dwDesiredAccess, BOOL bInheritHandle, DWORD dwProcessId);
__declspec(dllimport) HANDLE WINAPI CreateThread(LPVOID lpThreadAttributes, UINT_PTR dwStackSize, LPTHREAD_START_ROUTINE lpStartAddress, LPVOID lpParameter, DWORD dwCreationFlags, LPDWORD lpThreadId);
__declspec(dllimport) void WINAPI ExitProcess(UINT uExitCode);
__declspec(dllimport) HLOCAL WINAPI LocalFree(HLOCAL hMem);
__declspec(dllimport) ATOM WINAPI GlobalAddAtomW(LPCWSTR lpString);
__declspec(dllimport) UINT WINAPI GlobalGetAtomNameW(ATOM nAtom, LPWSTR lpBuffer, int nSize);
__declspec(dllimport) ATOM WINAPI GlobalDeleteAtom(ATOM nAtom);

__declspec(dllimport) UINT WINAPI RegisterWindowMessageW(LPCWSTR lpString);
__declspec(dllimport) LRESULT WINAPI CallNextHookEx(HHOOK hhk, int nCode, WPARAM wParam, LPARAM lParam);
__declspec(dllimport) BOOL WINAPI UnhookWindowsHookEx(HHOOK hhk);
__declspec(dllimport) HHOOK WINAPI SetWindowsHookExW(int idHook, HOOKPROC lpfn, HMODULE hMod, DWORD dwThreadId);
__declspec(dllimport) int WINAPI GetClassNameW(HWND hWnd, LPWSTR lpClassName, int nMaxCount);
__declspec(dllimport) BOOL WINAPI EnumChildWindows(HWND hWndParent, ENUMCHILDPROC lpEnumFunc, LPARAM lParam);
__declspec(dllimport) LRESULT WINAPI SendMessageTimeoutW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam, UINT fuFlags, UINT uTimeout, DWORD_PTR* lpdwResult);
__declspec(dllimport) HWND WINAPI GetDlgItem(HWND hDlg, int nIDDlgItem);
__declspec(dllimport) BOOL WINAPI IsWindowVisible(HWND hWnd);
__declspec(dllimport) HWND WINAPI GetParent(HWND hWnd);
__declspec(dllimport) HWND WINAPI GetWindow(HWND hWnd, UINT uCmd);
__declspec(dllimport) int WINAPI GetDlgCtrlID(HWND hWnd);
__declspec(dllimport) BOOL WINAPI SetWindowTextW(HWND hWnd, LPCWSTR lpString);
__declspec(dllimport) int WINAPI GetWindowTextW(HWND hWnd, LPWSTR lpString, int nMaxCount);
__declspec(dllimport) BOOL WINAPI IsWindow(HWND hWnd);
__declspec(dllimport) LRESULT WINAPI DefWindowProcW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam);
__declspec(dllimport) ATOM WINAPI RegisterClassExW(const WNDCLASSEXW* lpwcx);
__declspec(dllimport) HWND WINAPI CreateWindowExW(DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle, int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam);
__declspec(dllimport) BOOL WINAPI GetMessageW(MSG* lpMsg, HWND hWnd, UINT wMsgFilterMin, UINT wMsgFilterMax);
__declspec(dllimport) BOOL WINAPI TranslateMessage(const MSG* lpMsg);
__declspec(dllimport) LRESULT WINAPI DispatchMessageW(const MSG* lpMsg);
__declspec(dllimport) void WINAPI PostQuitMessage(int nExitCode);
__declspec(dllimport) BOOL WINAPI DestroyWindow(HWND hWnd);
__declspec(dllimport) BOOL WINAPI PostMessageW(HWND hWnd, UINT Msg, WPARAM wParam, LPARAM lParam);
__declspec(dllimport) DWORD WINAPI GetWindowThreadProcessId(HWND hWnd, LPDWORD lpdwProcessId);
__declspec(dllimport) HWND WINAPI GetShellWindow(void);

__declspec(dllimport) BOOL WINAPI SetWindowSubclass(HWND hWnd, SUBCLASSPROC pfnSubclass, UINT_PTR uIdSubclass, DWORD_PTR dwRefData);
__declspec(dllimport) BOOL WINAPI RemoveWindowSubclass(HWND hWnd, SUBCLASSPROC pfnSubclass, UINT_PTR uIdSubclass);
__declspec(dllimport) LRESULT WINAPI DefSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam);

__declspec(dllimport) HRESULT WINAPI SHParseDisplayName(LPCWSTR pszName, void* pbc, void** ppidl, DWORD sfgaoIn, DWORD* psfgaoOut);
__declspec(dllimport) void* WINAPI ILCreateFromPathW(LPCWSTR pszPath);
__declspec(dllimport) LPWSTR* WINAPI CommandLineToArgvW(LPCWSTR lpCmdLine, int* pNumArgs);

__declspec(dllimport) void WINAPI CoTaskMemFree(LPVOID pv);
}

// ---- ?? COM ???vtable ? BrowseObject ? +0x58? ----
struct IShellBrowserMin
{
    virtual HRESULT STDMETHODCALLTYPE QueryInterface(const void* riid, void** ppv) = 0;
    virtual ULONG STDMETHODCALLTYPE AddRef() = 0;
    virtual ULONG STDMETHODCALLTYPE Release() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetWindow(HWND* phwnd) = 0;
    virtual HRESULT STDMETHODCALLTYPE ContextSensitiveHelp(BOOL fEnterMode) = 0;
    virtual HRESULT STDMETHODCALLTYPE InsertMenusSB(HMENU hmenuShared, void* lpMenuWidths) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetMenuSB(HMENU hmenuShared, void* holemenuRes, HWND hwndActiveObject) = 0;
    virtual HRESULT STDMETHODCALLTYPE RemoveMenusSB(HMENU hmenuShared) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetStatusTextSB(const wchar_t* pszStatusText) = 0;
    virtual HRESULT STDMETHODCALLTYPE EnableModelessSB(BOOL fEnable) = 0;
    virtual HRESULT STDMETHODCALLTYPE TranslateAcceleratorSB(MSG* pmsg, WORD wID) = 0;
    virtual HRESULT STDMETHODCALLTYPE BrowseObject(void* pidl, UINT wFlags) = 0;
};

struct HookCtx
{
    HWND hwnd;
    HHOOK pinHook;
    HANDLE mapHandle;
    EnHookShared* shared;
};

static HINSTANCE g_hinst = NULL;
static UINT g_installMsg = 0;
static UINT g_cmdMsg = 0;
static HookCtx* g_ctxs[EN_MAX_CTXS];

#define EN_SUBCLASS_ID ((UINT_PTR)0x454E)

// ---- ???/????????? CRT? ----
static int en_wcslen(const wchar_t* s)
{
    int n = 0;
    if (!s) return 0;
    while (s[n]) ++n;
    return n;
}

static int en_wcscmp(const wchar_t* a, const wchar_t* b)
{
    if (!a) a = L"";
    if (!b) b = L"";
    while (*a && *a == *b) { ++a; ++b; }
    return (int)*a - (int)*b;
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

static HookCtx* FindCtx(HWND hwnd)
{
    for (int i = 0; i < EN_MAX_CTXS; ++i)
        if (g_ctxs[i] && g_ctxs[i]->hwnd == hwnd) return g_ctxs[i];
    return NULL;
}

static bool AddCtx(HookCtx* ctx)
{
    for (int i = 0; i < EN_MAX_CTXS; ++i)
        if (!g_ctxs[i]) { g_ctxs[i] = ctx; return true; }
    return false;
}

static HookCtx* RemoveCtx(HWND hwnd)
{
    for (int i = 0; i < EN_MAX_CTXS; ++i)
    {
        if (g_ctxs[i] && g_ctxs[i]->hwnd == hwnd)
        {
            HookCtx* c = g_ctxs[i];
            g_ctxs[i] = NULL;
            return c;
        }
    }
    return NULL;
}

// ---- ??????????? ----
struct EnumViewData { HWND view; };

static BOOL CALLBACK EnumViewProc(HWND h, LPARAM lp)
{
    wchar_t cls[128];
    if (GetClassNameW(h, cls, 128) > 0 && en_wcscmp(cls, L"SHELLDLL_DefView") == 0)
    {
        ((EnumViewData*)lp)->view = h;
        return FALSE;
    }
    return TRUE;
}

static HWND FindShellDefView(HWND dlg)
{
    if (!dlg || !IsWindow(dlg)) return NULL;
    wchar_t cls[128];
    if (GetClassNameW(dlg, cls, 128) > 0 && en_wcscmp(cls, L"SHELLDLL_DefView") == 0)
        return dlg;
    EnumViewData d;
    d.view = NULL;
    EnumChildWindows(dlg, EnumViewProc, (LPARAM)&d);
    return d.view;
}

static IShellBrowserMin* GetShellBrowser(HWND view)
{
    if (!view) return NULL;
    DWORD_PTR out = 0;
    if (!SendMessageTimeoutW(view, WM_GETISHELLBROWSER, 0, 0,
            SMTO_ABORTIFHUNG | SMTO_BLOCK, 2000, &out))
        return NULL;
    return (IShellBrowserMin*)out;
}

struct EnumEditData
{
    HWND preferred;
    HWND fallback;
};

static BOOL CALLBACK EnumEditProc(HWND h, LPARAM lp)
{
    EnumEditData* ed = (EnumEditData*)lp;
    wchar_t cls[64];
    if (GetClassNameW(h, cls, 64) <= 0 || en_wcscmp(cls, L"Edit") != 0) return TRUE;
    if (!IsWindowVisible(h)) return TRUE;
    int id = GetDlgCtrlID(h);
    HWND parent = GetParent(h);
    wchar_t pcls[64];
    en_zero(pcls, sizeof(pcls));
    if (parent) GetClassNameW(parent, pcls, 64);
    int pid = parent ? GetDlgCtrlID(parent) : -1;
    if (en_wcscmp(pcls, L"ComboBox") == 0 && pid == 0)
    {
        ed->preferred = h;
        return FALSE;
    }
    if (id == 1001 && ed->fallback == NULL)
        ed->fallback = h;
    return TRUE;
}

static HWND FindFileNameEdit(HWND dlg)
{
    // 1) ??????? id?1148 / 1152 / 1136???? Edit????? ComboBox?
    const int ids[4] = { 1148, 1152, 1136, 1001 };
    for (int i = 0; i < 4; ++i)
    {
        HWND c = GetDlgItem(dlg, ids[i]);
        if (!c || !IsWindowVisible(c)) continue;
        wchar_t cls[64];
        en_zero(cls, sizeof(cls));
        if (GetClassNameW(c, cls, 64) <= 0) continue;
        if (en_wcscmp(cls, L"Edit") == 0) return c;
        if (en_wcscmp(cls, L"ComboBox") == 0)
        {
            HWND child = GetWindow(c, GW_CHILD);
            while (child)
            {
                wchar_t ccls[64];
                en_zero(ccls, sizeof(ccls));
                if (GetClassNameW(child, ccls, 64) > 0 && en_wcscmp(ccls, L"Edit") == 0)
                    return child;
                child = GetWindow(child, GW_HWNDNEXT);
            }
        }
    }
    // 2) Win11 ??????ComboBox(id 0) -> Edit(id 1001)
    EnumEditData ed;
    ed.preferred = NULL;
    ed.fallback = NULL;
    EnumChildWindows(dlg, EnumEditProc, (LPARAM)&ed);
    if (ed.preferred) return ed.preferred;
    return ed.fallback;
}

static LRESULT HandleNavigate(HookCtx* ctx, const wchar_t* folder)
{
    EnHookShared* sh = ctx ? ctx->shared : NULL;
    if (!sh) return EN_ERR_SHARED_NULL;
    sh->extra = 0;

    // WM_USER+7 (WM_GETISHELLBROWSER) ???????????Listary ????????? IShellBrowser*
    IShellBrowserMin* browser = GetShellBrowser(ctx->hwnd);
    if (!browser)
    {
        // Legacy SHBrowseForFolder: BFFM_SETSELECTIONW (WM_USER+103=0x467), wParam=TRUE -> lParam path string
        DWORD_PTR out = 0;
        if (SendMessageTimeoutW(ctx->hwnd, 0x467, 1, (LPARAM)(UINT_PTR)folder,
                SMTO_ABORTIFHUNG | SMTO_BLOCK, 2500, &out))
            return EN_OK;
        sh->extra = (LONG)GetLastError();
        return EN_ERR_BROWSER_NULL;
    }

    void* pidl = NULL;
    HRESULT hr = SHParseDisplayName(folder, NULL, &pidl, 0, NULL);
    if ((hr < 0 || !pidl))
    {
        pidl = ILCreateFromPathW(folder);
        if (!pidl)
        {
            sh->extra = hr;
            return EN_ERR_PARSE_PIDL;
        }
    }

    hr = browser->BrowseObject(pidl, SBSP_SAMEBROWSER);
    CoTaskMemFree(pidl);
    if (hr < 0)
    {
        sh->extra = hr;
        return EN_ERR_BROWSE_FAILED;
    }
    return EN_OK;
}

static LRESULT HandleSetFileName(HookCtx* ctx, const wchar_t* fileName)
{
    EnHookShared* sh = ctx ? ctx->shared : NULL;
    if (!sh) return EN_ERR_SHARED_NULL;
    HWND edit = FindFileNameEdit(ctx->hwnd);
    if (!edit) return EN_ERR_EDIT_NOT_FOUND;
    if (!SetWindowTextW(edit, fileName))
    {
        sh->extra = (LONG)GetLastError();
        return EN_ERR_SETTEXT_FAILED;
    }
    wchar_t buf[1024];
    buf[0] = 0;
    GetWindowTextW(edit, buf, 1024);
    if (en_wcscmp(buf, fileName) != 0)
        return EN_ERR_READBACK_MISMATCH;
    return EN_OK;
}

static LRESULT CALLBACK EnDialogSubclass(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam,
    UINT_PTR uIdSubclass, DWORD_PTR dwRefData)
{
    HookCtx* ctx = (HookCtx*)dwRefData;
    if (g_cmdMsg != 0 && msg == g_cmdMsg)
    {
        EnHookShared* sh = ctx ? ctx->shared : NULL;
        if (!sh) return EN_ERR_SHARED_NULL;
        LONG cmd = sh->cmd;
        sh->extra = 0;
        if (cmd == EN_CMD_PING)
        {
            sh->result = EN_OK;
            return EN_OK;
        }
        if (cmd == EN_CMD_NAVIGATE)
        {
            const wchar_t* folder = (const wchar_t*)sh->data;
            LRESULT r = HandleNavigate(ctx, folder);
            sh->result = (LONG)r;
            return r;
        }
        if (cmd == EN_CMD_SET_FILENAME)
        {
            const wchar_t* name = (const wchar_t*)sh->data;
            LRESULT r = HandleSetFileName(ctx, name);
            sh->result = (LONG)r;
            return r;
        }
        sh->result = EN_ERR_UNKNOWN_CMD;
        return EN_ERR_UNKNOWN_CMD;
    }
    if (msg == WM_NCDESTROY)
    {
        RemoveWindowSubclass(hwnd, EnDialogSubclass, uIdSubclass);
        HookCtx* removed = RemoveCtx(hwnd);
        if (removed)
        {
            if (removed->pinHook) UnhookWindowsHookEx(removed->pinHook);
            if (removed->shared) UnmapViewOfFile(removed->shared);
            if (removed->mapHandle) CloseHandle(removed->mapHandle);
            HeapFree(GetProcessHeap(), 0, removed);
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }
    return DefSubclassProc(hwnd, msg, wParam, lParam);
}

static LRESULT CALLBACK EnPinHookProc(int nCode, WPARAM wParam, LPARAM lParam)
{
    return CallNextHookEx(NULL, nCode, wParam, lParam);
}

static bool InstallDialogSubclass(HWND dlg, HANDLE mapHandle, EnHookShared* shared)
{
    if (!dlg || !IsWindow(dlg)) return false;
    HookCtx* existing = FindCtx(dlg);
    if (existing)
    {
        if (mapHandle) CloseHandle(mapHandle);
        if (shared) existing->shared = shared;
        return true;
    }

    HookCtx* ctx = (HookCtx*)HeapAlloc(GetProcessHeap(), 8 /*HEAP_ZERO_MEMORY*/, sizeof(HookCtx));
    if (!ctx)
    {
        if (mapHandle) CloseHandle(mapHandle);
        return false;
    }
    ctx->hwnd = dlg;
    ctx->mapHandle = mapHandle;
    ctx->shared = shared;
    ctx->pinHook = NULL;

    if (!SetWindowSubclass(dlg, EnDialogSubclass, EN_SUBCLASS_ID, (DWORD_PTR)ctx))
    {
        if (mapHandle) CloseHandle(mapHandle);
        HeapFree(GetProcessHeap(), 0, ctx);
        return false;
    }

    // ??? WH_GETMESSAGE ???????? DLL ?????????????
    ctx->pinHook = SetWindowsHookExW(WH_GETMESSAGE, EnPinHookProc, g_hinst, GetCurrentThreadId());
    if (!ctx->pinHook)
    {
        RemoveWindowSubclass(dlg, EnDialogSubclass, EN_SUBCLASS_ID);
        if (mapHandle) CloseHandle(mapHandle);
        HeapFree(GetProcessHeap(), 0, ctx);
        return false;
    }

    if (!AddCtx(ctx))
    {
        // ??????????
        if (ctx->pinHook) UnhookWindowsHookEx(ctx->pinHook);
        RemoveWindowSubclass(dlg, EnDialogSubclass, EN_SUBCLASS_ID);
        if (mapHandle) CloseHandle(mapHandle);
        HeapFree(GetProcessHeap(), 0, ctx);
        return false;
    }
    return true;
}

// ???? HookHost ?? WH_CALLWNDPROC ??????
extern "C" __declspec(dllexport) LRESULT CALLBACK EnInstallHookProc(int nCode, WPARAM wParam, LPARAM lParam)
{
    if (nCode == HC_ACTION && lParam && g_installMsg != 0)
    {
        CWPSTRUCT* cwp = (CWPSTRUCT*)lParam;
        if (cwp->message == g_installMsg)
        {
            ATOM atom = (ATOM)(UINT_PTR)cwp->lParam;
            wchar_t mapName[256];
            mapName[0] = 0;
            if (atom >= 0xC000 && atom <= 0xFFFF)
                GlobalGetAtomNameW(atom, mapName, 256);
            if (mapName[0] == 0)
                en_wcscpy_s(mapName, 256, L"Local\\EveryNothingHookMem_v1");

            HANDLE hm = OpenFileMappingW(FILE_MAP_ALL_ACCESS, FALSE, mapName);
            EnHookShared* sh = NULL;
            if (hm)
            {
                sh = (EnHookShared*)MapViewOfFile(hm, FILE_MAP_ALL_ACCESS, 0, 0, EN_SHARED_SIZE);
                if (!sh)
                {
                    CloseHandle(hm);
                    hm = NULL;
                }
            }
            bool ok = InstallDialogSubclass(cwp->hwnd, hm, sh);
            if (sh) sh->result = ok ? 1 : 0;
            if (!ok && hm) CloseHandle(hm);
        }
    }
    return CallNextHookEx(NULL, nCode, wParam, lParam);
}

extern "C" __declspec(dllexport) LRESULT CALLBACK EnPinHookEntry(int nCode, WPARAM wParam, LPARAM lParam)
{
    return EnPinHookProc(nCode, wParam, lParam);
}

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_hinst = hinst;
        g_installMsg = RegisterWindowMessageW(L"EveryNothingHookInstall_v1");
        g_cmdMsg = RegisterWindowMessageW(L"EveryNothingHookCommand_v1");
        for (int i = 0; i < EN_MAX_CTXS; ++i) g_ctxs[i] = NULL;
    }
    return TRUE;
}

extern "C" BOOL WINAPI DllMainCRTStartup(HINSTANCE hinst, DWORD reason, LPVOID reserved)
{
    return DllMain(hinst, reason, reserved);
}



