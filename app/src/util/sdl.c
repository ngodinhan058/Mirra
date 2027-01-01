#include "sdl.h"

#include <assert.h>
#include <stdlib.h>

#include "util/log.h"

#ifdef _WIN32
#include <windows.h>
#include <SDL3/SDL_system.h>
#include <SDL3/SDL_timer.h>
#include "events.h"

// The foreground window belongs to WPF. SDL's relative mode requires its
// own top-level keyboard focus, which an embedded child does not have.
// This process hosts a single video window. Only consume motion delivered
// to that window while it owns focus, never background or global input.
static WNDPROC child_proc;
static HWND look_window;
static POINT cursor_before_look;

static bool
child_focused(HWND child) {
    return GetFocus() == child && IsWindowVisible(child)
        && GetForegroundWindow() == GetAncestor(child, GA_ROOT);
}

static void
end_look(HWND child, bool restore) {
    if (look_window == child) {
        look_window = NULL;
        ClipCursor(NULL);
        if (restore && child_focused(child)) {
            SetCursorPos(cursor_before_look.x, cursor_before_look.y);
        }
        SetCursor(LoadCursorW(NULL, MAKEINTRESOURCEW(32512)));
    }
}

static bool
center_look(HWND child) {
    RECT area;
    if (!child_focused(child) || !GetWindowRect(child, &area)
            || area.right <= area.left || area.bottom <= area.top) {
        return false;
    }
    if (!ClipCursor(&area)) return false;
    SetCursor(NULL);
    return SetCursorPos((area.left + area.right) / 2, (area.top + area.bottom) / 2);
}

static void
lose_child_focus(HWND hwnd) {
    end_look(hwnd, false);
    SDL_Event lost = {.type = SDL_EVENT_WINDOW_FOCUS_LOST};
    SDL_PushEvent(&lost);
    SDL_ResetKeyboard();
}

static LRESULT CALLBACK
video_proc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (msg == WM_KILLFOCUS || (msg == WM_SHOWWINDOW && !wp)) {
        // SDL may never emit FOCUS_LOST for a child. Release touches in
        // event order, including WASD and mouse buttons held during Alt+Tab.
        lose_child_focus(hwnd);
    } else if (msg == WM_DESTROY) {
        end_look(hwnd, false);
    } else if (look_window == hwnd && msg == WM_SETCURSOR) {
        SetCursor(NULL);
        return TRUE;
    } else if (look_window == hwnd && (msg == WM_SIZE || msg == WM_MOVE)) {
        if (!center_look(hwnd)) {
            lose_child_focus(hwnd);
        }
    }
    return CallWindowProcW(child_proc, hwnd, msg, wp, lp);
}

static void
fit_to_host(HWND child, HWND host) {
    RECT target, current;
    if (!GetClientRect(host, &target) || target.right <= 0 || target.bottom <= 0) {
        return;
    }
    if (GetWindowRect(child, &current)) {
        MapWindowPoints(HWND_DESKTOP, host, (POINT *) &current, 2);
        if (EqualRect(&current, &target)) return;
    }
    SetWindowPos(child, NULL, 0, 0, target.right, target.bottom,
                 SWP_NOZORDER | SWP_NOACTIVATE);
}

// Only the embedded SDL window accepts sidebar actions. Process the command
// with the other SDL events, never inside the Windows message callback.
static bool SDLCALL
game_message(void *userdata, MSG *message) {
    if (message->hwnd != userdata) {
        return true;
    }
    if (message->message == WM_MOUSEMOVE && look_window == message->hwnd) {
        HWND hwnd = message->hwnd;
        RECT rect;
        POINT pt;
        if (!child_focused(hwnd) || !GetWindowRect(hwnd, &rect) || !GetCursorPos(&pt)) {
            lose_child_focus(hwnd);
            return false;
        }
        int x = (rect.left + rect.right) / 2;
        int y = (rect.top + rect.bottom) / 2;
        // Ignore the synthetic motion back to center and stale queued moves.
        if (pt.x != x || pt.y != y) {
            if (!SetCursorPos(x, y)) {
                lose_child_focus(hwnd);
                return false;
            }
            SDL_Event motion = {.motion = {.type = SDL_EVENT_MOUSE_MOTION,
                .xrel = pt.x - x, .yrel = pt.y - y}};
            SDL_PushEvent(&motion);
        }
        return false;
    }
    // Resize and focus on the SDL thread. Never make the WPF dispatcher
    // wait synchronously for a different process during resize or teardown.
    if (message->message == WM_APP + 44 || message->message == WM_APP + 45) {
        HWND host = GetParent(message->hwnd);
        if (host && GetPropW(host, L"Mirra.VideoHost")) {
            if (message->message == WM_APP + 44) {
                fit_to_host(message->hwnd, host);
            } else if (IsWindowVisible(host)
                    && GetAncestor(host, GA_ROOT) == GetForegroundWindow()) {
                SetFocus(message->hwnd);
            }
        }
        return false;
    }
    if (message->message == WM_SYSKEYDOWN && message->wParam == VK_F4
            && (message->lParam & (1L << 29))) {
        PostMessageW(GetParent(message->hwnd), WM_APP + 46, (WPARAM)message->hwnd, 0);
        return false;
    }
    // Escape hatch when a profile owns F11 in fullscreen.
    if (message->message == WM_KEYDOWN && message->wParam == VK_F11 &&
            (GetKeyState(VK_CONTROL) & 0x8000) && (GetKeyState(VK_SHIFT) & 0x8000)) {
        if (!(message->lParam & (1L << 30)))
            PostMessageW(GetParent(message->hwnd), WM_APP + 42, (WPARAM) message->hwnd, 0);
        return false;
    }
    // SDL may reuse the last motion coordinates for a button-up. Preserve
    // the actual endpoint of a quick drag even when Windows coalesces moves.
    if (message->message == WM_LBUTTONUP) {
        SDL_Event release = {.user = {.type = SC_EVENT_CANVAS_RELEASE,
            .timestamp = SDL_GetTicksNS(), .data1 = (void *) message->lParam}};
        SDL_PushEvent(&release);
        return true;
    }
    if (message->message != WM_APP + 43) {
        return true;
    }
    SDL_Event event = {
        .user = {
            .type = SC_EVENT_GAME_COMMAND,
            .code = (int32_t) message->wParam,
            .data1 = (void *) message->lParam,
        }
    };
    SDL_PushEvent(&event);
    return false;
}

// Mirra creates a dedicated HWND for the video. Attach while SDL is still
// hidden, before the first frame and before creating the D3D swap chain.
static HWND
native_window(SDL_Window *window) {
    return SDL_GetPointerProperty(SDL_GetWindowProperties(window),
                                  SDL_PROP_WINDOW_WIN32_HWND_POINTER, NULL);
}

static bool
attach_to_host(SDL_Window *window, const char *value) {
    HWND host = (HWND) (uintptr_t) strtoull(value, NULL, 10);
    HWND hwnd = native_window(window);
    RECT rect;
    if (!hwnd || !host || !GetPropW(host, L"Mirra.VideoHost")
            || !GetClientRect(host, &rect)) {
        return false;
    }
    LONG_PTR style = GetWindowLongPtrW(hwnd, GWL_STYLE);
    style &= ~(WS_POPUP | WS_OVERLAPPEDWINDOW);
    SetWindowLongPtrW(hwnd, GWL_STYLE, style | WS_CHILD | WS_CLIPSIBLINGS);
    SetLastError(0);
    if (!SetParent(hwnd, host) && GetLastError() != 0) {
        return false;
    }
    if (!SetWindowPos(hwnd, NULL, 0, 0, rect.right, rect.bottom,
                      SWP_FRAMECHANGED | SWP_NOZORDER | SWP_NOACTIVATE)) {
        return false;
    }
    child_proc = (WNDPROC) SetWindowLongPtrW(hwnd, GWLP_WNDPROC, (LONG_PTR) video_proc);
    if (!child_proc) return false;
    SDL_SetWindowsMessageHook(game_message, hwnd);
    return SDL_SetBooleanProperty(SDL_GetWindowProperties(window),
                                  "mirra.embedded", true);
}
#endif

bool
sc_sdl_embedded(SDL_Window *window) {
#ifdef _WIN32
    return SDL_GetBooleanProperty(SDL_GetWindowProperties(window),
                                  "mirra.embedded", false);
#else
    (void) window;
    return false;
#endif
}

void
sc_sdl_fit_host(SDL_Window *window) {
#ifdef _WIN32
    if (sc_sdl_embedded(window)) {
        HWND hwnd = native_window(window);
        HWND host = GetParent(hwnd);
        if (host && GetPropW(host, L"Mirra.VideoHost")) {
            fit_to_host(hwnd, host);
        }
    }
#else
    (void) window;
#endif
}

void
sc_sdl_host_fullscreen(SDL_Window *window) {
#ifdef _WIN32
    HWND hwnd = native_window(window);
    PostMessageW(GetParent(hwnd), WM_APP + 42, (WPARAM) hwnd, 0);
#else
    (void) window;
#endif
}

void
sc_sdl_focus_child(SDL_Window *window) {
#ifdef _WIN32
    if (sc_sdl_embedded(window)) {
        HWND child = native_window(window);
        if (IsWindowVisible(child) && GetForegroundWindow() == GetAncestor(child, GA_ROOT)) {
            SetFocus(child);
        }
    }
#else
    (void) window;
#endif
}

bool
sc_sdl_set_mouse_look(SDL_Window *window, bool active) {
#ifdef _WIN32
    if (sc_sdl_embedded(window)) {
        HWND child = native_window(window);
        if (!active) {
            end_look(child, true);
            return true;
        }
        sc_sdl_focus_child(window);
        if (!child_focused(child) || !GetCursorPos(&cursor_before_look)) return false;
        look_window = child;
        if (!center_look(child)) {
            end_look(child, true);
            return false;
        }
        return true;
    }
#endif
    return SDL_SetWindowRelativeMouseMode(window, active);
}

SDL_Window *
sc_sdl_create_window(const char *title, int64_t x, int64_t y, int64_t width,
                     int64_t height, int64_t flags) {
    SDL_Window *window = NULL;

    SDL_PropertiesID props = SDL_CreateProperties();
    if (!props) {
        return NULL;
    }

    bool ok =
        SDL_SetStringProperty(props, SDL_PROP_WINDOW_CREATE_TITLE_STRING,
                              title);
    ok &= SDL_SetNumberProperty(props, SDL_PROP_WINDOW_CREATE_X_NUMBER, x);
    ok &= SDL_SetNumberProperty(props, SDL_PROP_WINDOW_CREATE_Y_NUMBER, y);
    ok &= SDL_SetNumberProperty(props, SDL_PROP_WINDOW_CREATE_WIDTH_NUMBER,
                                width);
    ok &= SDL_SetNumberProperty(props, SDL_PROP_WINDOW_CREATE_HEIGHT_NUMBER,
                                height);
    ok &= SDL_SetNumberProperty(props, SDL_PROP_WINDOW_CREATE_FLAGS_NUMBER,
                                flags);

    if (!ok) {
        SDL_DestroyProperties(props);
        return NULL;
    }

    window = SDL_CreateWindowWithProperties(props);
    SDL_DestroyProperties(props);
#ifdef _WIN32
    const char *host = getenv("MIRRA_VIDEO_HOST");
    if (window && host && !attach_to_host(window, host)) {
        SDL_DestroyWindow(window);
        SDL_SetError("Could not attach to Mirra video host");
        return NULL;
    }
#endif
    return window;
}

struct sc_size
sc_sdl_get_window_size(SDL_Window *window) {
    int width;
    int height;
    bool ok = SDL_GetWindowSize(window, &width, &height);
    if (!ok) {
        LOGE("Could not get window size: %s", SDL_GetError());
        LOGE("Please report the error");
        // fatal error
        abort();
    }

    struct sc_size size = {
        .width = width,
        .height = height,
    };
    return size;
}

struct sc_size
sc_sdl_get_window_size_in_pixels(SDL_Window *window) {
    int width;
    int height;
    bool ok = SDL_GetWindowSizeInPixels(window, &width, &height);
    if (!ok) {
        LOGE("Could not get window size in pixels: %s", SDL_GetError());
        LOGE("Please report the error");
        // fatal error
        abort();
    }

    struct sc_size size = {
        .width = width,
        .height = height,
    };
    return size;
}

void
sc_sdl_set_window_size(SDL_Window *window, struct sc_size size) {
    if (sc_sdl_embedded(window)) {
        return;
    }
    bool ok = SDL_SetWindowSize(window, size.width, size.height);
    if (!ok) {
        LOGD("Could not set window size: %s", SDL_GetError());
    }
}

struct sc_point
sc_sdl_get_window_position(SDL_Window *window) {
    int x;
    int y;
    bool ok = SDL_GetWindowPosition(window, &x, &y);
    if (!ok) {
        LOGE("Could not get window position: %s", SDL_GetError());
        LOGE("Please report the error");
        // fatal error
        abort();
    }

    struct sc_point point = {
        .x = x,
        .y = y,
    };
    return point;
}

float
sc_sdl_get_window_pixel_density(SDL_Window *window) {
    float density = SDL_GetWindowPixelDensity(window);
    if (density == 0) {
        LOGE("Could not get window pixel density: %s", SDL_GetError());
        LOGE("Please report the error");
        assert(!"unexpected");
        density = 1;
    }

    return density;
}

void
sc_sdl_set_window_position(SDL_Window *window, struct sc_point point) {
    if (sc_sdl_embedded(window)) {
        return;
    }
    bool ok = SDL_SetWindowPosition(window, point.x, point.y);
    if (!ok) {
        LOGD("Could not set window position: %s", SDL_GetError());
    }
}

void
sc_sdl_show_window(SDL_Window *window) {
    bool ok = SDL_ShowWindow(window);
    if (!ok) {
        LOGE("Could not show window: %s", SDL_GetError());
        assert(!"unexpected");
    }
#ifdef _WIN32
    if (ok && sc_sdl_embedded(window)) {
        HWND hwnd = native_window(window);
        PostMessageW(GetParent(hwnd), WM_APP + 41, (WPARAM) hwnd, 0);
    }
#endif
}

void
sc_sdl_hide_window(SDL_Window *window) {
    bool ok = SDL_HideWindow(window);
    if (!ok) {
        LOGE("Could not hide window: %s", SDL_GetError());
        assert(!"unexpected");
    }
}

bool
sc_sdl_render_clear(SDL_Renderer *renderer) {
    bool ok = SDL_RenderClear(renderer);
    if (!ok) {
        LOGW("Could not clear rendering: %s", SDL_GetError());
    }
    return ok;
}

void
sc_sdl_render_present(SDL_Renderer *renderer) {
    bool ok = SDL_RenderPresent(renderer);
    if (!ok) {
        LOGE("Could not render: %s", SDL_GetError());
        assert(!"unexpected");
    }
}
