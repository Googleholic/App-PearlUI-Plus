// Runs the hook DLL in this very process, on windows of its own, against a settings block of its own: what the buttons take away from a
// window, what they do, and that everything is given back when PearUI is gone. Shows a few small windows for some seconds.
//
// The program is called SnippingTool.exe (see test.ps1): an installed PearUI leaves that name alone, so its own buttons stay out of the way.
#define PEAR_BLOCK_NAME L"Local\\PearUI.WindowControls.test"
#include "../Shared.h"
#include <cstdio>
#include <cwchar>

static int failed;
static void Check(bool ok, const char* what) { printf("%s  %s\n", ok ? "ok  " : "FAIL", what); if (!ok) ++failed; }

static HWND askedFor; static int askedWhat = -1, answer = 1;
static UINT animate;
static HWND captionDown; static UINT captionMsg;
static bool menuSeen;

static LRESULT CALLBACK Proc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == animate) { askedFor = (HWND)w; askedWhat = (int)l; return answer; }
    return DefWindowProcW(h, m, w, l);
}

static void Pump(DWORD ms)
{
    for (ULONGLONG end = GetTickCount64() + ms; GetTickCount64() < end; Sleep(5))
    {
        MSG m;
        while (PeekMessageW(&m, nullptr, 0, 0, PM_REMOVE))
        {
            if ((m.message == WM_NCLBUTTONDOWN || m.message == WM_NCLBUTTONDBLCLK) && m.wParam == HTCAPTION) { captionDown = m.hwnd; captionMsg = m.message; continue; }
            TranslateMessage(&m);
            DispatchMessageW(&m);
        }
    }
}

static HWND Make(const wchar_t* title, DWORD style, HWND owner, int x)
{
    HWND h = CreateWindowExW(0, L"PearHookTest", title, style, x, 200, 420, 220, owner, nullptr, GetModuleHandleW(nullptr), nullptr);
    ShowWindow(h, SW_SHOWNOACTIVATE);
    return h;
}

static HWND StripOf(HWND owner)
{
    struct Find { HWND owner, found; } f = { owner, nullptr };
    EnumThreadWindows(GetCurrentThreadId(), [](HWND h, LPARAM p) -> BOOL {
        Find* f = (Find*)p; wchar_t c[40];
        if (GetClassNameW(h, c, 40) && !wcscmp(c, L"PearUILights") && GetWindow(h, GW_OWNER) == f->owner) { f->found = h; return FALSE; }
        return TRUE;
    }, (LPARAM)&f);
    return f.found;
}

static bool HasMenuBit(HWND h) { return (GetWindowLongPtrW(h, GWL_STYLE) & WS_SYSMENU) != 0; }
static bool Lit(HWND h) { return GetPropW(h, PEAR_LIGHTS_PROP) != nullptr; }

// Where button b is on a strip on the right (0 close, 1 minimise, 2 zoom), or the free place before them (-1). The sizes are those of PearHook.cpp.
static LPARAM At(HWND strip, int b)
{
    RECT r; GetClientRect(strip, &r);
    float s = GetDpiForWindow(strip) / 96.0f;
    float x = b < 0 ? 12 * s : r.right - (16 + 7 + b * 23) * s;
    return MAKELPARAM((int)x, r.bottom / 2);
}
static void Click(HWND strip, int b) { SendMessageW(strip, WM_LBUTTONDOWN, MK_LBUTTON, At(strip, b)); SendMessageW(strip, WM_LBUTTONUP, 0, At(strip, b)); }

static void CALLBACK LookForMenu(HWND h, UINT, UINT_PTR id, DWORD)
{
    KillTimer(h, id);
    HWND menu = FindWindowW(L"#32768", nullptr);
    menuSeen = menu && GetWindowThreadProcessId(menu, nullptr) == GetCurrentThreadId() && IsWindowVisible(menu);
    EndMenu();
}

int wmain(int argc, wchar_t** argv)
{
    if (argc < 2) return 2;
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    animate = RegisterWindowMessageW(PEAR_ANIMATE_MSG);
    WNDCLASSW wc = {}; wc.lpfnWndProc = Proc; wc.hInstance = GetModuleHandleW(nullptr); wc.lpszClassName = L"PearHookTest";
    wc.hbrBackground = (HBRUSH)(COLOR_WINDOW + 1); wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    RegisterClassW(&wc);

    // A process that stands in for PearUI, to be ended at the end.
    STARTUPINFOW si = { sizeof(si) }; PROCESS_INFORMATION pear = {}; wchar_t cmd[] = L"ping.exe -n 60 127.0.0.1";
    if (!CreateProcessW(nullptr, cmd, nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pear)) return 2;

    HANDLE map = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(PearBlock), PEAR_BLOCK_NAME);
    PearBlock* b = (PearBlock*)MapViewOfFile(map, FILE_MAP_WRITE, 0, 0, sizeof(PearBlock));
    HWND receiver = CreateWindowExW(0, L"PearHookTest", L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, wc.hInstance, nullptr);
    b->size = sizeof(PearBlock); b->version = PEAR_BLOCK_VERSION; b->position = 1; b->ownerPid = pear.dwProcessId;
    b->flags = PEAR_FLAG_DIALOGS | PEAR_FLAG_ZOOM_MENU; b->animHwnd = (UINT64)(UINT_PTR)receiver; b->enabled = 1;

    const DWORD dialog = WS_POPUP | WS_CAPTION | WS_SYSMENU;
    HWND plain = Make(L"Plain", WS_OVERLAPPEDWINDOW, nullptr, 100);
    HWND child = Make(L"Dialog", dialog, plain, 560);
    HWND stuck = Make(L"No close", dialog, plain, 1020);
    HWND bare = Make(L"No buttons", WS_POPUP | WS_CAPTION, plain, 1480);
    EnableMenuItem(GetSystemMenu(stuck, FALSE), SC_CLOSE, MF_BYCOMMAND | MF_GRAYED);
    Pump(200);

    HMODULE dll = LoadLibraryW(argv[1]);
    HOOKPROC hook = dll ? (HOOKPROC)GetProcAddress(dll, "GetMsgProc") : nullptr;
    if (!hook || !SetWindowsHookExW(WH_GETMESSAGE, hook, dll, GetCurrentThreadId())) { printf("no hook\n"); TerminateProcess(pear.hProcess, 0); return 2; }
    PostThreadMessageW(GetCurrentThreadId(), RegisterWindowMessageW(PEAR_REFRESH_MSG), 0, 0);
    Pump(600);

    Check(Lit(plain) && !HasMenuBit(plain) && IsWindowVisible(StripOf(plain)), "a window loses Windows' buttons and gets ours");
    Check(Lit(child) && !HasMenuBit(child) && IsWindowVisible(StripOf(child)), "so does a dialog");
    Check(!Lit(bare), "a dialog without a close button is left alone");

    HWND strip = StripOf(plain);
    askedWhat = -1; Click(strip, 1);
    Check(askedFor == plain && askedWhat == 1, "minimise is asked of PearUI");
    askedWhat = -1; SendMessageW(strip, WM_MOUSEMOVE, 0, At(strip, 2)); SendMessageW(strip, WM_TIMER, 2, 0);
    Check(askedFor == plain && askedWhat == 2, "resting on zoom asks for the menu of places");
    SendMessageW(strip, WM_MOUSELEAVE, 0, 0);
    captionDown = nullptr; SendMessageW(strip, WM_LBUTTONDOWN, MK_LBUTTON, At(strip, -1)); Pump(50);
    Check(captionDown == plain && captionMsg == WM_NCLBUTTONDOWN, "beside the buttons the window can be dragged");
    captionDown = nullptr; SendMessageW(strip, WM_LBUTTONDBLCLK, MK_LBUTTON, At(strip, -1)); Pump(50);
    Check(captionDown == plain && captionMsg == WM_NCLBUTTONDBLCLK, "and double-clicked");
    SetTimer(plain, 77, 400, LookForMenu); SendMessageW(plain, WM_SYSCOMMAND, SC_KEYMENU, ' '); Pump(100);
    Check(menuSeen && !HasMenuBit(plain), "Alt+Space brings the window's menu");
    menuSeen = false; SetTimer(plain, 77, 400, LookForMenu); SendMessageW(plain, WM_NCRBUTTONUP, HTCAPTION, MAKELPARAM(200, 210)); Pump(100);
    Check(menuSeen && !HasMenuBit(plain), "so does a right-click on the title bar");
    EnableWindow(plain, FALSE); askedWhat = -1; Click(strip, 0);
    Check(askedWhat == -1, "a window waiting for its dialog does not close");
    EnableWindow(plain, TRUE);
    askedWhat = -1; Click(StripOf(stuck), 0);
    Check(askedWhat == -1 && IsWindow(stuck), "a close button the app switched off does nothing");
    askedWhat = -1; Click(StripOf(child), 1);
    Check(askedWhat == -1, "a dialog has no minimise button");
    answer = 0; Click(StripOf(child), 0); Pump(100);
    Check(!IsWindow(child), "close works when PearUI does not answer");
    PostMessageW(plain, WM_SYSCOMMAND, SC_MAXIMIZE, 0); Pump(500);
    Check(IsZoomed(plain) && !HasMenuBit(plain), "maximised by command, still ours");
    ShowWindow(plain, SW_RESTORE); Pump(200);

    TerminateProcess(pear.hProcess, 0);
    ULONGLONG gone = GetTickCount64();
    while (Lit(plain) && GetTickCount64() - gone < 8000) Pump(50);
    printf("      given back after %llu ms\n", GetTickCount64() - gone);
    Check(!Lit(plain) && HasMenuBit(plain) && !StripOf(plain), "PearUI gone: the window has Windows' buttons again");
    Check(!Lit(stuck) && HasMenuBit(stuck) && !StripOf(stuck), "and so has the dialog");
    return failed ? 1 : 0;
}
