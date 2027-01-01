#include "keymap.h"

#include <assert.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <SDL3/SDL.h>

#include "android/input.h"
#include "control_msg.h"
#include "controller.h"
#include "screen.h"
#include "util/log.h"
#include "util/sdl.h"

#define SC_KEYMAP_DEFAULT_CONFIG "scrcpy_keymap.ini"
#define SC_KEYMAP_BTN_RADIUS_PX 22.0f
#define SC_KEYMAP_DRAG_THRESHOLD_PX 5.0f
#define SC_KEYMAP_PANEL_WIDTH_PX 246.0f

static inline float
clampf(float v, float lo, float hi) {
    if (v < lo) return lo;
    if (v > hi) return hi;
    return v;
}

static inline bool
pt_in_rect(float x, float y, SDL_FRect r) {
    return x >= r.x && x <= r.x + r.w && y >= r.y && y <= r.y + r.h;
}

static void
frame_norm_to_renderer(const struct sc_screen *screen, float nx, float ny,
                       float *rx, float *ry) {
    float cx, cy;
    switch (screen->orientation) {
        case SC_ORIENTATION_0:
            cx = nx; cy = ny; break;
        case SC_ORIENTATION_90:
            cx = 1.0f - ny; cy = nx; break;
        case SC_ORIENTATION_180:
            cx = 1.0f - nx; cy = 1.0f - ny; break;
        case SC_ORIENTATION_270:
            cx = ny; cy = 1.0f - nx; break;
        case SC_ORIENTATION_FLIP_0:
            cx = 1.0f - nx; cy = ny; break;
        case SC_ORIENTATION_FLIP_90:
            cx = 1.0f - ny; cy = 1.0f - nx; break;
        case SC_ORIENTATION_FLIP_180:
            cx = nx; cy = 1.0f - ny; break;
        default:
            cx = ny; cy = nx; break;
    }

    *rx = screen->rect.x + cx * screen->rect.w;
    *ry = screen->rect.y + cy * screen->rect.h;
}

static bool
window_to_frame_norm(struct sc_screen *screen, float wx, float wy,
                     float *nx, float *ny) {
    if (!screen->video || !screen->frame_size.width || !screen->frame_size.height
            || !screen->rect.w || !screen->rect.h) {
        return false;
    }

    struct sc_point pt =
        sc_screen_convert_window_to_frame_coords(screen, wx, wy);
    *nx = clampf((float) pt.x / (float) screen->frame_size.width, 0.0f, 1.0f);
    *ny = clampf((float) pt.y / (float) screen->frame_size.height, 0.0f, 1.0f);
    return true;
}

static float
joystick_pixel_radius(const struct sc_keymap *km,
                      const struct sc_screen *screen) {
    float min_dim = MIN(screen->rect.w, screen->rect.h);
    return km->joy.radius * min_dim;
}

static void
send_touch(struct sc_controller *controller, struct sc_size frame_size,
           uint64_t pointer_id, enum android_motionevent_action action,
           float nx, float ny) {
    if (!controller || !frame_size.width || !frame_size.height) {
        return;
    }

    int32_t x = (int32_t) (clampf(nx, 0.0f, 1.0f) * (float) frame_size.width);
    int32_t y = (int32_t) (clampf(ny, 0.0f, 1.0f) * (float) frame_size.height);
    x = CLAMP(x, 0, (int32_t) frame_size.width - 1);
    y = CLAMP(y, 0, (int32_t) frame_size.height - 1);

    struct sc_control_msg msg = {
        .type = SC_CONTROL_MSG_TYPE_INJECT_TOUCH_EVENT,
        .inject_touch_event = {
            .action = action,
            .action_button = 0,
            .buttons = 0,
            .pointer_id = pointer_id,
            .position = {
                .screen_size = frame_size,
                .point = { .x = x, .y = y },
            },
            .pressure = (action == AMOTION_EVENT_ACTION_UP) ? 0.0f : 1.0f,
        },
    };

    if (!sc_controller_push_msg(controller, &msg)) {
        LOGW("Could not inject keymap touch event");
    }
}

static bool
is_mouse(SDL_Keycode key) {
    return (key & UINT32_C(0x80000000)) != 0;
}

static void
button_touch(struct sc_keymap_button *b, size_t i, struct sc_controller *controller,
             struct sc_size size, enum android_motionevent_action action) {
    if (action == AMOTION_EVENT_ACTION_DOWN) {
        b->x = b->nx;
        b->y = b->ny;
    }
    b->pressed = action != AMOTION_EVENT_ACTION_UP;
    send_touch(controller, size, SC_POINTER_ID_KEYMAP_BTN_BASE - i, action, b->x, b->y);
}

static void
cancel_button(struct sc_keymap_button *b, size_t i, struct sc_controller *controller,
              struct sc_size size) {
    if (b->pressed) button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
    b->held = false;
    b->remaining = 0;
    b->due = 0;
}

static void
update_joystick_touch(struct sc_keymap *km, struct sc_controller *controller,
                      const struct sc_screen *screen);

static void
set_mouse_look_active(struct sc_keymap *km, bool active,
                      struct sc_screen *screen,
                      struct sc_controller *controller) {
    if (km->aim.look_active == active) {
        return;
    }
    if (screen && screen->window &&
            !sc_sdl_set_mouse_look(screen->window, active) && active) {
        LOGW("Could not capture the mouse for View");
        return;
    }
    km->aim.look_active = active;
    if (!active) {
        if (km->aim.touch_down && screen) {
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_AIM,
                       AMOTION_EVENT_ACTION_UP, km->aim.cur_nx, km->aim.cur_ny);
            km->aim.touch_down = false;
        }
        // Releasing mouse capture must also lift any held mouse touches.
        if (is_mouse(km->joy.key_up)) km->joy.up_held = false;
        if (is_mouse(km->joy.key_down)) km->joy.down_held = false;
        if (is_mouse(km->joy.key_left)) km->joy.left_held = false;
        if (is_mouse(km->joy.key_right)) km->joy.right_held = false;
        if (screen && km->joy.active) update_joystick_touch(km, controller, screen);
        for (size_t i = 0; i < km->button_count; ++i) {
            struct sc_keymap_button *b = &km->buttons[i];
            if (screen && is_mouse(b->key)) {
                cancel_button(b, i, controller, screen->frame_size);
            }
        }
    } else {
        km->aim.cur_nx = km->aim.nx;
        km->aim.cur_ny = km->aim.ny;
    }
    LOGI("Mouse look %s", active ? "ON" : "OFF");
}

static void
new_profile_id(struct sc_keymap_profile *p) {
    for (int i = 0; i < 4; i++) {
        snprintf(p->id + i * 8, 9, "%08x", (unsigned) SDL_rand_bits());
    }
}

static void
profile_init_defaults(struct sc_keymap_profile *prof, const char *name,
                      bool with_aim) {
    memset(prof, 0, sizeof(*prof));
    new_profile_id(prof);
    snprintf(prof->name, sizeof(prof->name), "%.31s", name);

    prof->joy.enabled = true;
    prof->joy.nx = 0.18f;
    prof->joy.ny = 0.72f;
    prof->joy.radius = 0.14f;
    prof->joy.key_up = SDLK_W;
    prof->joy.key_down = SDLK_S;
    prof->joy.key_left = SDLK_A;
    prof->joy.key_right = SDLK_D;

    prof->aim.enabled = with_aim;
    prof->aim.nx = 0.62f;
    prof->aim.ny = 0.45f;
    prof->aim.sensitivity = prof->aim.sensitivity_y = 1.0f;
    prof->camera = (struct sc_keymap_camera){.nx=.65f, .ny=.5f, .speed=1.f};
    prof->aim.toggle_key = SDLK_LALT;

    struct {
        SDL_Keycode key;
        float nx;
        float ny;
    } defaults[] = {
        { SDLK_SPACE, 0.88f, 0.66f },
        { SDLK_F,     0.73f, 0.84f },
        { SDLK_Q,     0.80f, 0.56f },
        { SDLK_E,     0.88f, 0.48f },
        { SDLK_R,     0.72f, 0.62f },
    };
    for (size_t i = 0; i < ARRAY_LEN(defaults); ++i) {
        prof->buttons[prof->button_count++] = (struct sc_keymap_button) {
            .key = defaults[i].key,
            .nx = defaults[i].nx,
            .ny = defaults[i].ny,
            .pressed = false,
        };
    }
}

static void
sync_working_to_profile(struct sc_keymap *km) {
    if (km->current_profile >= km->profile_count) {
        return;
    }
    struct sc_keymap_profile *p = &km->profiles[km->current_profile];
    p->joy = km->joy;
    p->joy.up_held = false;
    p->joy.down_held = false;
    p->joy.left_held = false;
    p->joy.right_held = false;
    p->joy.active = false;

    p->camera = km->camera;
    p->camera.held = 0;
    p->camera.due = 0;
    p->aim = km->aim;
    p->aim.look_active = false;
    p->aim.touch_down = false;

    p->button_count = km->button_count;
    for (size_t i = 0; i < km->button_count; ++i) {
        p->buttons[i] = km->buttons[i];
        p->buttons[i].pressed = p->buttons[i].held = false;
        p->buttons[i].due = 0;
    }
}

// Tokens keep queued sidebar changes from affecting a different selection.
static void
select_timing(struct sc_keymap *km, int index) {
    km->selected_tool = SC_KEYMAP_DRAG_NONE;
    km->sequence_open = km->sequence_new = false;
    km->timing_index = index;
    km->timing_token = (km->timing_token % 32767) + 1;
}

static void
sync_profile_to_working(struct sc_keymap *km) {
    select_timing(km, -1);
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_index = -1;
    if (km->current_profile >= km->profile_count) {
        return;
    }
    const struct sc_keymap_profile *p = &km->profiles[km->current_profile];
    km->joy = p->joy;
    km->joy.up_held = false;
    km->joy.down_held = false;
    km->joy.left_held = false;
    km->joy.right_held = false;
    km->joy.active = false;

    km->camera = p->camera;
    km->aim = p->aim;
    km->aim.look_active = false;
    km->aim.touch_down = false;

    km->button_count = p->button_count;
    for (size_t i = 0; i < p->button_count; ++i) {
        km->buttons[i] = p->buttons[i];
        km->buttons[i].held = km->buttons[i].pressed = false;
        km->buttons[i].due = 0;
    }
}

static void
switch_profile(struct sc_keymap *km, size_t idx,
               struct sc_screen *screen, struct sc_controller *controller) {
    if (idx >= km->profile_count || idx == km->current_profile) {
        return;
    }
    sc_keymap_release_all(km, screen, controller);
    sync_working_to_profile(km);
    km->current_profile = idx;
    sync_profile_to_working(km);
    sc_keymap_save(km);
    LOGI("Switched keymap profile to '%s'", km->profiles[idx].name);
}

static void
commit_rename(struct sc_keymap *km) {
    if (!km->renaming_profile) {
        return;
    }
    if (km->rename_buf[0] != '\0' && km->current_profile < km->profile_count) {
        snprintf(km->profiles[km->current_profile].name,
                 sizeof(km->profiles[km->current_profile].name),
                 "%.31s", km->rename_buf);
        sc_keymap_save(km);
    }
    km->renaming_profile = false;
}

static void
keymap_init_default_profiles(struct sc_keymap *km) {
    km->profile_count = 3;
    profile_init_defaults(&km->profiles[0], "Default", true);
    profile_init_defaults(&km->profiles[1], "FPS / Shooter", true);
    km->profiles[1].buttons[2].key = SDLK_1;
    km->profiles[1].buttons[3].key = SDLK_2;
    profile_init_defaults(&km->profiles[2], "MOBA", false);
    km->current_profile = 0;
    sync_profile_to_working(km);
}

struct sc_keymap_snapshot {
    struct sc_keymap_profile profiles[SC_KEYMAP_MAX_PROFILES];
    size_t count, current;
    bool active;
};

void
sc_keymap_init(struct sc_keymap *km, bool active, const char *config_path) {
    memset(km, 0, sizeof(*km));
    km->active = active;
    km->edit_mode = false;
    km->point_list = getenv("MIRRA_POINT_LIST") != NULL;
    km->host_confirm = getenv("MIRRA_CONFIRM_EDIT") != NULL;
    const char *motion = getenv("MIRRA_WIDGET_MOTION");
    km->widget_motion = motion && !strcmp(motion, "1");
    km->show_overlay = true;
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_index = -1;
    km->rebind_target = SC_KEYMAP_REBIND_NONE;
    km->rebind_index = -1;
    km->timing_index = -1;

    if (getenv("MIRRA_APP_PROFILES")) {
        km->per_app = km->suspended = true;
        km->active = false;
        km->profile_count = 1;
        profile_init_defaults(&km->profiles[0], "Unname-1", false);
        km->profiles[0].button_count = 0;
        km->profiles[0].joy.enabled = false;
        sync_profile_to_working(km);
        return;
    }
    const char *path = config_path ? config_path : SC_KEYMAP_DEFAULT_CONFIG;
    km->config_path = strdup(path);

    keymap_init_default_profiles(km);
    if (sc_keymap_load(km)) {
        LOGI("Loaded keymap from %s (%u profiles, active: %s)",
             km->config_path, (unsigned) km->profile_count,
             km->profiles[km->current_profile].name);
    }
}

void
sc_keymap_destroy(struct sc_keymap *km) {
    free(km->before_edit);
    km->before_edit = NULL;
    if (km->disc) SDL_DestroyTexture(km->disc);
    if (km->keycap) SDL_DestroyTexture(km->keycap);
    if (km->wide_keycap) SDL_DestroyTexture(km->wide_keycap);
    if (km->font_sm) { TTF_CloseFont(km->font_sm); km->font_sm = NULL; }
    if (km->font_md) { TTF_CloseFont(km->font_md); km->font_md = NULL; }
    if (km->font_lg) { TTF_CloseFont(km->font_lg); km->font_lg = NULL; }
    if (km->text_engine) {
        TTF_DestroyRendererTextEngine(km->text_engine);
        km->text_engine = NULL;
    }
    if (km->ttf_attempted) {
        TTF_Quit();
    }
    free(km->config_path);
    km->config_path = NULL;
}

void
sc_keymap_release_all(struct sc_keymap *km,
                      struct sc_screen *screen,
                      struct sc_controller *controller) {
    struct sc_size frame_size = screen ? screen->frame_size : (struct sc_size){0, 0};

    if (km->edit_mode) {
        km->drag_target = SC_KEYMAP_DRAG_NONE;
        km->drag_index = -1;
        km->ignore_next_mouse_up = false;
        km->captured_mouse_button = 0;
        km->discard_pressed = 0;
        km->discard_key = 0;
        km->discard_focused = false;
    }
    if (km->camera.held) {
        send_touch(controller, frame_size, SC_POINTER_ID_KEYMAP_CAMERA,
                   AMOTION_EVENT_ACTION_UP, km->camera.x, km->camera.y);
        km->camera.held = 0;
        km->camera.due = 0;
    }
    if (km->aim.look_active) {
        set_mouse_look_active(km, false, screen, controller);
    }

    if (km->joy.active) {
        send_touch(controller, frame_size, SC_POINTER_ID_KEYMAP_JOYSTICK,
                   AMOTION_EVENT_ACTION_UP, km->joy.cur_nx, km->joy.cur_ny);
        km->joy.active = false;
    }
    km->joy.up_held = false;
    km->joy.down_held = false;
    km->joy.left_held = false;
    km->joy.right_held = false;

    for (size_t i = 0; i < km->button_count; ++i) {
        cancel_button(&km->buttons[i], i, controller, frame_size);
    }
}

static void
update_ime_bypass(const struct sc_keymap *km, struct sc_screen *screen) {
    bool bypass = (km->active || km->edit_mode) && !km->renaming_profile;
    // Mirra owns the foreground HWND. The embedded renderer only has child
    // focus, so use normal key messages with their physical scan codes.
    SDL_SetHint(SDL_HINT_WINDOWS_RAW_KEYBOARD, bypass && !km->docked ? "1" : "0");
    if (screen && screen->window) {
        if (bypass) {
            SDL_StopTextInput(screen->window);
        } else {
            SDL_StartTextInput(screen->window);
        }
    }
}

void
sc_keymap_set_active(struct sc_keymap *km, bool active,
                     struct sc_screen *screen,
                     struct sc_controller *controller) {
    if (km->active == active) {
        return;
    }
    if (!active) {
        sc_keymap_release_all(km, screen, controller);
    }
    km->active = active;
    update_ime_bypass(km, screen);
    LOGI("Keymap %s", active ? "enabled" : "disabled");
}

void
sc_keymap_set_edit_mode(struct sc_keymap *km, bool edit_mode,
                        struct sc_screen *screen,
                        struct sc_controller *controller) {
    // An unfinished drop must not silently disappear when Save is clicked.
    if (km->edit_mode == edit_mode || km->confirm_discard ||
            (!edit_mode && km->docked && km->rebind_is_new && !km->suspended)) {
        return;
    }
    km->save_failed = false;
    select_timing(km, -1);
    commit_rename(km);
    km->dropdown_open = false;
    km->toolbar_dropdown_open = false;
    km->ignore_next_mouse_up = false;

    if (edit_mode) {
        struct sc_keymap_snapshot *original = malloc(sizeof(*original));
        if (!original) {
            LOGE("Could not snapshot the keymap");
            return;
        }
        sc_keymap_release_all(km, screen, controller);
        sync_working_to_profile(km);
        original->count = km->profile_count;
        original->current = km->current_profile;
        original->active = km->active;
        km->draft_active = !km->per_app || !km->app_saved || km->active;
        memcpy(original->profiles, km->profiles, sizeof(km->profiles));
        km->before_edit = original;
        km->drag_target = SC_KEYMAP_DRAG_NONE;
        km->drag_index = -1;
        km->rebind_target = SC_KEYMAP_REBIND_NONE;
        km->rebind_index = -1;
        km->rebind_is_new = false;
        km->edit_mode = true;
        LOGI("Keymap edit mode enabled");
    } else {
        if (km->rebind_target == SC_KEYMAP_REBIND_BUTTON
                && km->rebind_index >= 0 && km->rebind_is_new
                && (size_t) km->rebind_index < km->button_count) {
            size_t idx = (size_t) km->rebind_index;
            memmove(&km->buttons[idx], &km->buttons[idx + 1],
                    (km->button_count - idx - 1) * sizeof(km->buttons[0]));
            --km->button_count;
        }
        km->rebind_target = SC_KEYMAP_REBIND_NONE;
        km->rebind_index = -1;
        km->rebind_is_new = false;
        km->drag_target = SC_KEYMAP_DRAG_NONE;
        km->edit_mode = false;
        if (sc_keymap_save(km)) {
            LOGI("Keymap saved to %s", km->config_path);
            free(km->before_edit);
            km->before_edit = NULL;
            if (km->per_app) {
                km->app_saved = true;
                km->resume_active = km->draft_active;
            }
            km->active = !km->suspended && km->draft_active;
        } else {
            LOGW("Could not save keymap to %s", km->config_path);
            km->save_failed = true;
            km->edit_mode = true;
        }
    }
    update_ime_bypass(km, screen);
}

static void
discard_edits(struct sc_keymap *km, struct sc_screen *screen) {
    struct sc_keymap_snapshot *original = km->before_edit;
    if (!km->edit_mode || !original) return;
    memcpy(km->profiles, original->profiles, sizeof(km->profiles));
    km->profile_count = original->count;
    km->current_profile = original->current;
    km->resume_active = original->active;
    km->active = original->active && !km->suspended;
    free(original);
    km->before_edit = NULL;
    km->edit_mode = km->renaming_profile = km->rebind_is_new = false;
    km->save_failed = km->suppress_next_text_input = false;
    km->dropdown_open = km->toolbar_dropdown_open = false;
    km->rebind_target = SC_KEYMAP_REBIND_NONE;
    km->rebind_index = km->drag_index = -1;
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_moved = km->ignore_next_mouse_up = false;
    km->captured_mouse_button = 0;
    km->rename_buf[0] = 0;
    sync_profile_to_working(km);
    update_ime_bypass(km, screen);
}

static bool
host_discard(const struct sc_keymap *km) {
    return km->docked && km->host_confirm;
}

static void
request_discard(struct sc_keymap *km) {
    if (!km->edit_mode || km->confirm_discard) return;
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_index = -1;
    km->discard_pressed = 0;
    km->discard_key = 0;
    km->discard_focused = false;
    km->confirm_discard = true;
}

static void
resolve_discard(struct sc_keymap *km, struct sc_screen *screen, bool discard) {
    km->confirm_discard = false;
    if (discard) discard_edits(km, screen);
}

static void
discard_key_event(struct sc_keymap *km, struct sc_screen *screen,
                  SDL_Keycode key, bool down) {
    // Only a matching key release can commit. Nothing leaks to a newly
    // restored layout, even if the confirmation key is also mapped.
    if (!down) {
        if (key && km->discard_key == key)
            resolve_discard(km, screen, km->discard_focused);
        return;
    }
    km->discard_key = 0;
    km->discard_pressed = 0;
    switch (key) {
        case SDLK_ESCAPE: resolve_discard(km, screen, false); break;
        case SDLK_LEFT: km->discard_focused = false; break;
        case SDLK_RIGHT: km->discard_focused = true; break;
        case SDLK_TAB: km->discard_focused = !km->discard_focused; break;
        case SDLK_RETURN:
        case SDLK_KP_ENTER:
        case SDLK_SPACE: km->discard_key = key; break;
    }
}

// Share the same pixel bounds between the standalone renderer and hit tests.
struct discard_layout {
    SDL_FRect card, keep, discard;
    float scale;
};

static struct discard_layout
discard_layout(const struct sc_screen *screen, float density) {
    int w, h;
    if (!screen->window || !SDL_GetWindowSizeInPixels(screen->window, &w, &h)) {
        w = (int) screen->rect.w;
        h = (int) screen->rect.h;
    }
    float s = MIN(density, MIN(w / 440.f, h / 232.f));
    float x = (w - 408*s) / 2, y = (h - 200*s) / 2;
    return (struct discard_layout) {
        .card = {x, y, 408*s, 200*s},
        .keep = {x+24*s, y+136*s, 176*s, 40*s},
        .discard = {x+208*s, y+136*s, 176*s, 40*s},
        .scale = s,
    };
}

// Convert a display-space vector to device pixels before normalizing it.
static void
frame_delta(const struct sc_screen *screen, float *x, float *y) {
    float dx = *x, dy = *y;
    float temp = dx;
    switch (screen->orientation) {
        case SC_ORIENTATION_90: dx = dy; dy = -temp; break;
        case SC_ORIENTATION_180: dx = -dx; dy = -dy; break;
        case SC_ORIENTATION_270: dx = -dy; dy = temp; break;
        case SC_ORIENTATION_FLIP_0: dx = -dx; break;
        case SC_ORIENTATION_FLIP_90: dx = -dy; dy = -temp; break;
        case SC_ORIENTATION_FLIP_180: dy = -dy; break;
        case SC_ORIENTATION_FLIP_270: dx = dy; dy = temp; break;
        default: break;
    }
    *x = dx;
    *y = dy;
}

static void
update_joystick_touch(struct sc_keymap *km, struct sc_controller *controller,
                      const struct sc_screen *screen) {
    struct sc_size frame_size = screen->frame_size;
    float dx = 0.0f;
    float dy = 0.0f;
    if (km->joy.left_held)  dx -= 1.0f;
    if (km->joy.right_held) dx += 1.0f;
    if (km->joy.up_held)    dy -= 1.0f;
    if (km->joy.down_held)  dy += 1.0f;

    bool any_held = (dx != 0.0f || dy != 0.0f);
    if (!any_held) {
        if (km->joy.active) {
            send_touch(controller, frame_size, SC_POINTER_ID_KEYMAP_JOYSTICK,
                       AMOTION_EVENT_ACTION_UP, km->joy.cur_nx, km->joy.cur_ny);
            km->joy.active = false;
        }
        return;
    }

    frame_delta(screen, &dx, &dy);
    float len = sqrtf(dx * dx + dy * dy);
    dx /= len;
    dy /= len;

    float rx = km->joy.radius;
    float ry = km->joy.radius;
    if (frame_size.width && frame_size.height) {
        float min_dim = (float) MIN(frame_size.width, frame_size.height);
        rx = (km->joy.radius * min_dim) / (float) frame_size.width;
        ry = (km->joy.radius * min_dim) / (float) frame_size.height;
    }

    float target_nx = clampf(km->joy.nx + dx * rx, 0.0f, 1.0f);
    float target_ny = clampf(km->joy.ny + dy * ry, 0.0f, 1.0f);

    if (!km->joy.active) {
        send_touch(controller, frame_size, SC_POINTER_ID_KEYMAP_JOYSTICK,
                   AMOTION_EVENT_ACTION_DOWN, km->joy.nx, km->joy.ny);
        km->joy.active = true;
    }

    send_touch(controller, frame_size, SC_POINTER_ID_KEYMAP_JOYSTICK,
               AMOTION_EVENT_ACTION_MOVE, target_nx, target_ny);
    km->joy.cur_nx = target_nx;
    km->joy.cur_ny = target_ny;
}

static void
delete_button(struct sc_keymap *km, size_t idx) {
    if (idx >= km->button_count) {
        return;
    }
    // Deleting any item can change the indices of pending sidebar commands.
    int sel = km->timing_index;
    select_timing(km, sel == (int)idx ? -1 : sel - (sel > (int)idx));
    memmove(&km->buttons[idx], &km->buttons[idx + 1],
            (km->button_count - idx - 1) * sizeof(km->buttons[0]));
    --km->button_count;
}

struct timing_range {
    unsigned min_ms, max_ms, standard_ms;
};

static const struct timing_range timing_ranges[] = {
    [SC_MAP_TOUCH]   = {0, 1000, 0},
    [SC_MAP_DOUBLE]  = {50, 500, 110},
    [SC_MAP_REPEAT]  = {50, 1000, 110},
    [SC_MAP_LONG]    = {100, 5000, 650},
    [SC_MAP_TOGGLE]  = {0, 30000, 0},
    [SC_MAP_SWIPE]   = {1, 30000, 180},
    [SC_MAP_RELEASE] = {0, 2000, 0},
    [SC_MAP_BURST]   = {50, 1000, 110},
    [SC_MAP_MACRO]   = {0, 0, 0},
    [SC_MAP_SCRIPT]  = {0, 0, 0},
};

static unsigned
button_ms(const struct sc_keymap_button *b) {
    return b->timing_ms ? b->timing_ms : timing_ranges[b->action].standard_ms;
}

static void
set_button_ms(struct sc_keymap_button *b, unsigned ms) {
    const struct timing_range *r = &timing_ranges[b->action];
    if (ms >= r->min_ms && ms <= r->max_ms)
        b->timing_ms = ms == r->standard_ms ? 0 : (uint16_t) ms;
}

#include "keymap_swipe.inc"

static void
replace_mouse_binding(struct sc_keymap *km, SDL_Keycode key, int keep, bool aim) {
    if (!is_mouse(key)) return;
    if (!aim && km->aim.toggle_key == key) km->aim.toggle_key = SDLK_LALT;
    for (int i = (int) km->button_count - 1; i >= 0; --i) {
        if (km->buttons[i].key == key && i != keep) delete_button(km, (size_t) i);
    }
}

#include "keymap_sequence.inc"

static bool
dispatch_binding(struct sc_keymap *km, struct sc_screen *screen,
                 struct sc_controller *controller, SDL_Keycode key,
                 bool down, bool repeat) {
    bool matched = false;
    for (size_t i = 0; i < km->button_count; ++i) {
        struct sc_keymap_button *b = &km->buttons[i];
        if (b->key != key) continue;
        matched = true;
        if (repeat || b->held == down) continue;
        b->held = down;
        struct sc_size size = screen->frame_size;
        unsigned ms = button_ms(b);
        uint64_t now = SDL_GetTicks();
        if (is_sequence(b)) {
            if (!down) continue;
            if (b->due) cancel_button(b,i,controller,size);
            else if (b->sequence.count) {
                b->step_index = 0;
                b->remaining = b->sequence.loops;
                start_step(b,i,controller,size,now);
            }
        } else if (b->action == SC_MAP_TOUCH) {
            if (down) {
                if (b->pressed) button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
                b->started = now;
                b->due = 0;
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_DOWN);
            } else if (now < b->started + ms) {
                b->due = b->started + ms;
            } else {
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
            }
        } else if (b->action == SC_MAP_TOGGLE) {
            if (down) {
                button_touch(b, i, controller, size, b->pressed ? AMOTION_EVENT_ACTION_UP
                                                               : AMOTION_EVENT_ACTION_DOWN);
                b->due = b->pressed && ms ? now + ms : 0;
            }
        } else if (b->action == SC_MAP_RELEASE) {
            // Pressing again before the delay expires cancels the queued tap.
            b->due = !down && ms ? now + ms : 0;
            if (!down && !ms) {
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_DOWN);
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
            }
        } else if (down && !b->due) {
            b->started = now;
            button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_DOWN);
            if (b->action == SC_MAP_DOUBLE || b->action == SC_MAP_REPEAT ||
                    b->action == SC_MAP_BURST) {
                if (b->action == SC_MAP_BURST) b->remaining = b->taps-1;
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
                b->due = now + ms;
            } else {
                b->due = now + (b->action == SC_MAP_LONG ? ms : MIN(ms, 12));
            }
        } else if (!down && b->action == SC_MAP_REPEAT) {
            b->due = 0;
        }
    }
    return matched;
}

// A single deadline per gesture. Never block input or wait for a new video frame.
static int
tick_gestures(struct sc_screen *screen, uint64_t now) {
    struct sc_keymap *km = &screen->keymap;
    if (!km->active || km->edit_mode || !screen->controller) return -1;
    if (screen->paused || screen->disconnected) return -1;
    struct sc_controller *controller = screen->controller;
    struct sc_size size = screen->frame_size;
    int wait = -1;
    struct sc_keymap_camera *c = &km->camera;
    if (c->held) {
        if (now >= c->due) {
            // SDL arrow keycodes are consecutive in right, left, down, up order.
            float dx = !!(c->held & 1) - !!(c->held & 2);
            float dy = !!(c->held & 4) - !!(c->held & 8);
            frame_delta(screen, &dx, &dy);
            float step = c->speed * .012f * MIN(size.width, size.height);
            if (dx && dy) step *= .7071f;
            if (size.width && size.height && (dx || dy)) {
                c->x = clampf(c->x + dx * step / size.width, 0, 1);
                c->y = clampf(c->y + dy * step / size.height, 0, 1);
                send_touch(controller, size, SC_POINTER_ID_KEYMAP_CAMERA,
                           AMOTION_EVENT_ACTION_MOVE, c->x, c->y);
                if (fabsf(c->x-c->nx) >= .22f || fabsf(c->y-c->ny) >= .22f ||
                        c->x == 0 || c->y == 0 || c->x == 1 || c->y == 1) {
                    send_touch(controller, size, SC_POINTER_ID_KEYMAP_CAMERA,
                               AMOTION_EVENT_ACTION_UP, c->x, c->y);
                    c->x = c->nx;
                    c->y = c->ny;
                    send_touch(controller, size, SC_POINTER_ID_KEYMAP_CAMERA,
                               AMOTION_EVENT_ACTION_DOWN, c->x, c->y);
                }
            }
            c->due = now + 12;
        }
        wait = (int)(c->due - now);
    }
    for (size_t i = 0; i < km->button_count; ++i) {
        struct sc_keymap_button *b = &km->buttons[i];
        if (!b->due) continue;
        if (now >= b->due) {
            b->due = 0;
            if (is_sequence(b)) {
                advance_step(b,i,controller,size,now);
                if (!b->due && km->show_overlay) sc_screen_request_render(screen);
            } else if (b->action == SC_MAP_SWIPE) {
                unsigned ms = button_ms(b);
                swipe_position(b, now - b->started);
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_MOVE);
                if (now < b->started + ms) b->due = MIN(now + 12, b->started + ms);
            } else if (b->action == SC_MAP_DOUBLE || b->action == SC_MAP_REPEAT ||
                       b->action == SC_MAP_RELEASE || b->action == SC_MAP_BURST) {
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_DOWN);
                if ((b->action == SC_MAP_REPEAT && b->held) ||
                        (b->action == SC_MAP_BURST && --b->remaining))
                    b->due = now + button_ms(b);
            }
            if (!is_sequence(b) && (b->action != SC_MAP_SWIPE || !b->due)) {
                button_touch(b, i, controller, size, AMOTION_EVENT_ACTION_UP);
                if (km->show_overlay && !b->due) sc_screen_request_render(screen);
            }
        }
        if (b->due && (wait < 0 || b->due - now < (uint64_t) wait))
            wait = (int) (b->due - now);
    }
    return wait;
}

int
sc_keymap_tick(struct sc_screen *screen, uint64_t now) {
    int wait = tick_gestures(screen, now);
    struct sc_keymap *km = &screen->keymap;
    if (km->drag_target == SC_KEYMAP_DRAG_RECORD && !km->recording_idle) {
        uint64_t idle_at = km->recording.started + km->recording.timing_ms + 40;
        if (now >= idle_at) km->recording_idle = true;
        else wait = (int)(idle_at-now);
    }
    if (km->widget_redraw && screen->window_shown && !screen->disconnected) {
        // Live frames advance the effect themselves. Wake up only on a still frame.
        if (now >= km->widget_redraw) {
            km->widget_redraw = 0;
            sc_screen_request_render(screen);
        }
        if (km->widget_redraw > now) {
            int delay = (int) (km->widget_redraw - now);
            if (wait < 0 || delay < wait) wait = delay;
        }
    }
    return wait;
}

static SDL_Keycode *
direction_key(struct sc_keymap *km, int index) {
    switch (index) {
        case 0: return &km->joy.key_up;
        case 1: return &km->joy.key_left;
        case 2: return &km->joy.key_down;
        default: return &km->joy.key_right;
    }
}

static void
finish_binding(struct sc_keymap *km, SDL_Keycode key) {
    int index = km->rebind_index;
    bool point = km->rebind_target == SC_KEYMAP_REBIND_BUTTON;
    bool fresh = km->rebind_is_new;
    if (!key) {
        if (point && km->rebind_is_new && index >= 0) delete_button(km, (size_t) index);
    } else if (km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY) {
        km->aim.toggle_key = key;
    } else if (km->rebind_target == SC_KEYMAP_REBIND_DIRECTION) {
        SDL_Keycode *target = direction_key(km, index);
        for (int i = 0; i < 4; i++) {
            SDL_Keycode *other = direction_key(km, i);
            if (*other == key) *other = *target;
        }
        *target = key;
    } else if (point && index >= 0 && (size_t) index < km->button_count) {
        km->buttons[index].key = key;
        select_timing(km, index);
    }
    // A new program may still be cancelled. Keep its previous mouse binding until Apply.
    bool draft = key && fresh && point && km->timing_index >= 0 &&
                 is_sequence(&km->buttons[km->timing_index]);
    if (!draft) replace_mouse_binding(km,key,point ? index : -1,
                                      km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY);
    km->rebind_target = SC_KEYMAP_REBIND_NONE;
    km->rebind_index = km->drag_index = -1;
    km->rebind_is_new = km->ignore_next_mouse_up = false;
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    if (draft) open_sequence(km,true);
}

static int
count_key_occurrences(const struct sc_keymap *km, SDL_Keycode key);

bool
sc_keymap_handle_key(struct sc_keymap *km, const SDL_KeyboardEvent *event,
                     struct sc_screen *screen,
                     struct sc_controller *controller) {
    SDL_Keycode key = event->key;
    // Fallback to physical scancode when IME/Unikey alters or swallows keycode
    if (event->scancode != SDL_SCANCODE_UNKNOWN) {
        SDL_Keycode raw_key =
            SDL_GetKeyFromScancode(event->scancode, SDL_KMOD_NONE, false);
        if (raw_key != SDLK_UNKNOWN) {
            key = raw_key;
        } else if (key == SDLK_UNKNOWN) {
            key = SDL_SCANCODE_TO_KEYCODE(event->scancode);
        }
    }
    bool down = event->type == SDL_EVENT_KEY_DOWN;
    bool repeat = event->repeat;

    if (km->confirm_discard) {
        if (!host_discard(km) && !repeat) discard_key_event(km, screen, key, down);
        return true;
    }
    if (km->sequence_open) return true;
    if (km->edit_mode && key == SDLK_ESCAPE) {
        if (down && !repeat) request_discard(km);
        return true;
    }

    if (km->suspended && km->edit_mode && key != SDLK_F10) return true;
    // Profile inline rename input
    if (km->edit_mode && km->renaming_profile) {
        if (down) {
            if (key == SDLK_RETURN || key == SDLK_KP_ENTER) {
                commit_rename(km);
                update_ime_bypass(km, screen);
            } else if (key == SDLK_BACKSPACE) {
                size_t len = strlen(km->rename_buf);
                if (len > 0) {
                    km->rename_buf[len - 1] = '\0';
                }
            }
        }
        return true;
    }

    // KEY? takes priority over shortcuts. The inline prompt assigns Esc.
    if (km->edit_mode && km->rebind_target != SC_KEYMAP_REBIND_NONE) {
        if (down && !repeat && key) finish_binding(km, key);
        km->suppress_next_text_input = true;
        return true;
    }
    if (key >= SDLK_F7 && key <= SDLK_F11 &&
            (km->edit_mode || !km->active || !count_key_occurrences(km, key))) {
        if (key == SDLK_F11) return !down || repeat;
        if (down && !repeat) {
            int command = key == SDLK_F7 ? 4 : key == SDLK_F8 ? 3 : key == SDLK_F9 ? 1 : 2;
            sc_keymap_command(screen, command, 0);
        }
        return true;
    }
    if (km->edit_mode) {
        km->suppress_next_text_input = true;
        return true;
    }

    if (!km->active || !controller || screen->paused || screen->disconnected) {
        return false;
    }

    // Mouse Look toggle key
    if (km->aim.enabled && key == km->aim.toggle_key) {
        if (down && !repeat) {
            set_mouse_look_active(km, !km->aim.look_active, screen, controller);
            km->suppress_next_text_input = true;
        }
        return true;
    }

    if (km->aim.look_active && key == SDLK_ESCAPE && down && !repeat && !count_key_occurrences(km, key)) {
        set_mouse_look_active(km, false, screen, controller);
        return true;
    }

    if (km->camera.enabled && key >= SDLK_RIGHT && key <= SDLK_UP) {
        struct sc_keymap_camera *c = &km->camera;
        uint8_t bit = 1u << (key - SDLK_RIGHT);
        if (down && !c->held) {
            c->x = c->nx;
            c->y = c->ny;
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_CAMERA,
                       AMOTION_EVENT_ACTION_DOWN, c->x, c->y);
            c->due = SDL_GetTicks() + 1;
        }
        bool was_held = c->held != 0;
        if (down) c->held |= bit;
        else c->held &= ~bit;
        if (was_held && !c->held) {
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_CAMERA,
                       AMOTION_EVENT_ACTION_UP, c->x, c->y);
            c->due = 0;
        }
        return true;
    }

    // Joystick WASD handling
    if (km->joy.enabled) {
        bool matched = true;
        if (key == km->joy.key_up) {
            if (!repeat && km->joy.up_held != down) {
                km->joy.up_held = down;
                update_joystick_touch(km, controller, screen);
            }
        } else if (key == km->joy.key_down) {
            if (!repeat && km->joy.down_held != down) {
                km->joy.down_held = down;
                update_joystick_touch(km, controller, screen);
            }
        } else if (key == km->joy.key_left) {
            if (!repeat && km->joy.left_held != down) {
                km->joy.left_held = down;
                update_joystick_touch(km, controller, screen);
            }
        } else if (key == km->joy.key_right) {
            if (!repeat && km->joy.right_held != down) {
                km->joy.right_held = down;
                update_joystick_touch(km, controller, screen);
            }
        } else {
            matched = false;
        }

        if (matched) {
            if (down) {
                km->suppress_next_text_input = true;
            }
            return true;
        }
    }

    if (dispatch_binding(km, screen, controller, key, down, repeat)) {
        if (down) {
            km->suppress_next_text_input = true;
        }
        return true;
    }

    return false;
}

bool
sc_keymap_handle_text_input(struct sc_keymap *km, const char *text,
                            struct sc_screen *screen) {
    if (km->sequence_open || (km->suspended && km->edit_mode)) return true;
    if (km->confirm_discard) return true;
    if (km->edit_mode && km->renaming_profile) {
        if (text) {
            for (const char *p = text; *p; ++p) {
                unsigned char c = (unsigned char) *p;
                if (c >= 32 && c < 127 && c != '[' && c != ']') {
                    size_t len = strlen(km->rename_buf);
                    if (len + 1 < sizeof(km->rename_buf)) {
                        km->rename_buf[len] = (char) c;
                        km->rename_buf[len + 1] = '\0';
                    }
                }
            }
            sc_screen_request_render(screen);
        }
        return true;
    }
    if (km->edit_mode) {
        return true;
    }
    if (km->suppress_next_text_input) {
        km->suppress_next_text_input = false;
        return true;
    }
    return false;
}

// --- UI Layout Helpers ---

struct ui_toolbar_rects {
    SDL_FRect bar;
    SDL_FRect btn_profile;
    SDL_FRect btn_edit;
    SDL_FRect btn_toggle;
    SDL_FRect btn_hints;
    SDL_FRect btn_fill;
    SDL_FRect btn_collapse;
    float item_h;
};

static struct ui_toolbar_rects
get_toolbar_rects(const struct sc_keymap *km, const struct sc_screen *screen,
                  float scale) {
    float bh = 26.0f * scale;
    float pad = 6.0f * scale;
    float cw = 28.0f * scale;
    float y = screen->rect.y + 10.0f * scale;

    struct ui_toolbar_rects r;
    memset(&r, 0, sizeof(r));
    r.item_h = 28.0f * scale;

    if (km->toolbar_collapsed) {
        float total_w = cw + pad * 2.0f;
        float total_h = bh + pad * 2.0f;
        float x = screen->rect.x + screen->rect.w - total_w - 10.0f * scale;
        r.bar = (SDL_FRect){ x, y, total_w, total_h };
        r.btn_collapse = (SDL_FRect){ x + pad, y + pad, cw, bh };
        return r;
    }

    float pw = 104.0f * scale;
    float bw = 46.0f * scale;
    float gap = 5.0f * scale;
    float total_w = pw + bw * 4.0f + cw + gap * 5.0f + pad * 2.0f;
    float total_h = bh + pad * 2.0f;

    float x = screen->rect.x + screen->rect.w - total_w - 10.0f * scale;

    r.bar          = (SDL_FRect){ x, y, total_w, total_h };
    r.btn_profile  = (SDL_FRect){ x + pad, y + pad, pw, bh };
    r.btn_edit     = (SDL_FRect){ x + pad + pw + gap, y + pad, bw, bh };
    r.btn_toggle   = (SDL_FRect){ x + pad + pw + bw + gap * 2.0f, y + pad, bw, bh };
    r.btn_hints    = (SDL_FRect){ x + pad + pw + (bw + gap) * 2.0f + gap, y + pad, bw, bh };
    r.btn_fill     = (SDL_FRect){ x + pad + pw + (bw + gap) * 3.0f + gap, y + pad, bw, bh };
    r.btn_collapse = (SDL_FRect){ x + pad + pw + (bw + gap) * 4.0f + gap, y + pad, cw, bh };
    return r;
}

struct ui_panel_rects {
    SDL_FRect panel;
    SDL_FRect btn_flip;
    SDL_FRect dropdown_btn;
    SDL_FRect btn_rename;
    float dropdown_item_h;

    SDL_FRect tool_click;
    SDL_FRect tool_wasd;
    SDL_FRect tool_view;

    SDL_FRect btn_joy_dec;
    SDL_FRect btn_joy_inc;
    SDL_FRect btn_aim_key;
    SDL_FRect btn_sens_dec;
    SDL_FRect btn_sens_inc;

    SDL_FRect chk_hints;
    SDL_FRect chk_active;
    SDL_FRect btn_restore;
    SDL_FRect btn_save;
};

static struct ui_panel_rects
get_panel_rects(const struct sc_keymap *km, const struct sc_screen *screen,
                float scale) {
    float margin = 10.0f * scale;
    float pw = MIN(SC_KEYMAP_PANEL_WIDTH_PX * scale, screen->rect.w * 0.44f);
    float px = km->panel_on_left
             ? (screen->rect.x + margin)
             : (screen->rect.x + screen->rect.w - pw - margin);
    float py = screen->rect.y + margin;
    float ph = screen->rect.h - margin * 2.0f;

    struct ui_panel_rects p;
    p.panel = (SDL_FRect){ px, py, pw, ph };

    float pad = 12.0f * scale;
    p.btn_flip = (SDL_FRect){ px + pw - pad - 24.0f * scale, py + 10.0f * scale, 24.0f * scale, 22.0f * scale };

    // Profile dropdown + Rename pencil button
    float prof_y = py + 40.0f * scale;
    float ren_w = 28.0f * scale;
    p.dropdown_btn = (SDL_FRect){ px + pad, prof_y, pw - pad * 2.0f - ren_w - 6.0f * scale, 28.0f * scale };
    p.btn_rename   = (SDL_FRect){ p.dropdown_btn.x + p.dropdown_btn.w + 6.0f * scale, prof_y, ren_w, 28.0f * scale };
    p.dropdown_item_h = 28.0f * scale;

    float col_w = (pw - pad * 3.0f) * 0.5f;
    float row_h = 50.0f * scale;
    float top_y = prof_y + 38.0f * scale;
    float gap_y = 8.0f * scale;

    p.tool_click = (SDL_FRect){ px + pad, top_y, col_w, row_h };
    p.tool_wasd  = (SDL_FRect){ px + pad * 2.0f + col_w, top_y, col_w, row_h };
    p.tool_view  = (SDL_FRect){ px + pad, top_y + row_h + gap_y, pw - pad * 2, row_h };

    float sbtn_w = 32.0f * scale;
    float joy_y = top_y + (row_h + gap_y) * 2.0f + 10.0f * scale;
    p.btn_joy_dec = (SDL_FRect){ px + pad, joy_y, sbtn_w, 26.0f * scale };
    p.btn_joy_inc = (SDL_FRect){ px + pw - pad - sbtn_w, joy_y, sbtn_w, 26.0f * scale };

    float aim_y = joy_y + 32.0f * scale;
    p.btn_aim_key = (SDL_FRect){ px + pad, aim_y, pw - pad * 2.0f, 26.0f * scale };

    float sens_y = aim_y + 32.0f * scale;
    p.btn_sens_dec = (SDL_FRect){ px + pad, sens_y, sbtn_w, 26.0f * scale };
    p.btn_sens_inc = (SDL_FRect){ px + pw - pad - sbtn_w, sens_y, sbtn_w, 26.0f * scale };

    float chk_y = py + ph - 104.0f * scale;
    p.chk_hints  = (SDL_FRect){ px + pad, chk_y, pw - pad * 2.0f, 24.0f * scale };
    p.chk_active = (SDL_FRect){ px + pad, chk_y + 26.0f * scale, pw - pad * 2.0f, 24.0f * scale };

    float btn_y = py + ph - 44.0f * scale;
    p.btn_restore = (SDL_FRect){ px + pad, btn_y, col_w, 32.0f * scale };
    p.btn_save    = (SDL_FRect){ px + pad * 2.0f + col_w, btn_y, col_w, 32.0f * scale };

    return p;
}

static SDL_FRect
get_close_badge_rect(float cx, float cy, float r, float scale) {
    float sz = 18.0f * scale;
    return (SDL_FRect){
        .x = cx + r * .71f - sz * .5f,
        .y = cy - r * .71f - sz * .5f,
        .w = sz,
        .h = sz,
    };
}

static SDL_FRect
get_joy_resize_handle_rect(float cx, float cy, float r, float scale) {
    float sz = 18.0f * scale;
    return (SDL_FRect){
        .x = cx + r * 0.7071f - sz * 0.5f,
        .y = cy + r * 0.7071f - sz * 0.5f,
        .w = sz,
        .h = sz,
    };
}

struct key_label {
    float x, y, anchor_x, anchor_y, half_width;
};

// Separate overlapping labels without changing the underlying touch targets.
// The renderer and mouse hit tests use exactly the same layout.
static void
layout_keys(const struct sc_keymap *km, const struct sc_screen *screen,
            float scale, struct key_label *labels) {
    for (size_t i = 0; i < km->button_count; ++i) {
        const struct sc_keymap_button *b = &km->buttons[i];
        struct key_label *p = &labels[i];
        bool swipe = b->action == SC_MAP_SWIPE;
        frame_norm_to_renderer(screen, swipe ? b->end_x : b->nx, swipe ? b->end_y : b->ny,
                               &p->anchor_x, &p->anchor_y);
        bool compact = b->key > SDLK_SPACE && b->key < 127;
        p->half_width = (compact && !b->action ? 19.f : 27.f) * scale;
        p->x = p->anchor_x;
        p->y = p->anchor_y;
        if (km->drag_target == SC_KEYMAP_DRAG_BUTTON && km->drag_moved
                && km->drag_index == (int) i) continue;
        float best = 1e9f;
        for (int n = 0; n <= (int) i * 4; ++n) {
            float x = p->anchor_x, y = p->anchor_y;
            if (n) {
                const struct key_label *q = &labels[(n-1)/4];
                switch ((n-1)%4) {
                    case 0: y = q->y - 45 * scale; break;
                    case 1: y = q->y + 45 * scale; break;
                    case 2: x = q->x - q->half_width - p->half_width - 9 * scale; break;
                    case 3: x = q->x + q->half_width + p->half_width + 9 * scale; break;
                }
            }
            x = clampf(x, screen->rect.x + p->half_width,
                       screen->rect.x + screen->rect.w - p->half_width);
            y = clampf(y, screen->rect.y + 19 * scale,
                       screen->rect.y + screen->rect.h - 19 * scale);
            float dx = x - p->anchor_x, dy = y - p->anchor_y;
            float cost = dx * dx + dy * dy;
            if (cost >= best) continue;
            bool clear = true;
            for (size_t j = 0; j < i; ++j) {
                const struct key_label *q = &labels[j];
                if (fabsf(x - q->x) < p->half_width + q->half_width + 8 * scale
                        && fabsf(y - q->y) < 44 * scale) {
                    clear = false;
                    break;
                }
            }
            if (clear) {
                p->x = x;
                p->y = y;
                best = cost;
                if (!n) break;
            }
        }
    }
}

static int
hit_test_button(const struct sc_keymap *km, const struct sc_screen *screen,
                float rx, float ry, float scale) {
    struct key_label labels[SC_KEYMAP_MAX_BUTTONS];
    layout_keys(km, screen, scale, labels);
    for (int i = (int) km->button_count - 1; i >= 0; --i) {
        if (fabsf(rx - labels[i].x) <= labels[i].half_width &&
                fabsf(ry - labels[i].y) <= 18 * scale) return i;
    }
    return -1;
}

static SDL_FRect
label_close_rect(const struct key_label *p, float scale) {
    return (SDL_FRect){p->x + p->half_width - 12 * scale, p->y - 24 * scale,
                       18 * scale, 18 * scale};
}

static bool
hit_test_circle(const struct sc_screen *screen, float nx, float ny,
                float rx, float ry, float r_px) {
    float cx, cy;
    frame_norm_to_renderer(screen, nx, ny, &cx, &cy);
    float dx = rx - cx;
    float dy = ry - cy;
    return (dx * dx + dy * dy) <= r_px * r_px;
}

static void
add_new_button_at(struct sc_keymap *km, float nx, float ny) {
    if (km->button_count >= SC_KEYMAP_MAX_BUTTONS) {
        return;
    }
    select_timing(km, -1);
    size_t idx = km->button_count++;
    km->buttons[idx] = (struct sc_keymap_button){
        .key = SDLK_UNKNOWN,
        .nx = nx,
        .ny = ny,
        .pressed = false,
    };
    km->rebind_target = SC_KEYMAP_REBIND_BUTTON;
    km->rebind_index = (int) idx;
    km->rebind_is_new = true;
}

// Command numbers match GameCommand in Mirra/GamePanel.cs.
#include "keymap_apps.inc"
#include "keymap_editor.inc"

void
sc_keymap_command(struct sc_screen *screen, int command, int value) {
    struct sc_keymap *km = &screen->keymap;
    struct sc_controller *controller = screen->controller;
    if (command >= 46 && command <= 51) {
        sequence_command(km,command,(uint32_t)value);
        return;
    }
    if (km->sequence_open && (command < 33 || command > 38)) return;
    if (command >= 64 && command <= 109) {
        if (km->edit_mode && !km->suspended && !km->confirm_discard &&
                km->rebind_target == SC_KEYMAP_REBIND_NONE && km->drag_target == SC_KEYMAP_DRAG_NONE)
            place_tool(km,screen,command-64,value);
        return;
    }
    if (km->per_app) {
        if (command >= 33) {
            app_command(screen, command, value);
            return;
        }
        if (km->suspended && command != 4 && command != 3 &&
                !(km->edit_mode && (command == 2 || command == 29 || command == 30))) return;
        if (!km->app_saved && command == 1) return;
    }
    if (km->confirm_discard) {
        if (command == 30 && host_discard(km)) resolve_discard(km, screen, value == 1);
        return;
    }
    switch (command) {
        case 29: request_discard(km); return;
        case 30: return; // Never discard without a pending prompt.
        case 1: // Toggle mapping
            if (km->edit_mode) {
                if (km->per_app && km->rebind_target == SC_KEYMAP_REBIND_NONE)
                    km->draft_active = !km->draft_active;
                return;
            }
            sc_keymap_set_active(km, !km->active, screen, controller);
            return;
        case 2:
            sc_keymap_set_edit_mode(km, !km->edit_mode, screen, controller);
            return;
        case 3: km->show_overlay = !km->show_overlay; return;
        case 4: sc_screen_toggle_stretch(screen); return;
        case 28: { // Select a point from the list.
            unsigned idx = (unsigned)value & 0xffff;
            if (!km->edit_mode || idx >= km->button_count || !km->buttons[idx].key ||
                    ((unsigned)value >> 16) != km->timing_token ||
                    km->drag_target != SC_KEYMAP_DRAG_NONE) return;
            if (km->rebind_target != SC_KEYMAP_REBIND_NONE) {
                if (km->rebind_target != SC_KEYMAP_REBIND_BUTTON || km->rebind_is_new) return;
                finish_binding(km, 0);
            }
            select_timing(km, (int)idx);
            return;
        }
        case 27: // Changing group or page closes the selected point's controls.
            if (km->edit_mode && km->timing_index >= 0 &&
                    km->drag_target == SC_KEYMAP_DRAG_NONE &&
                    km->rebind_target == SC_KEYMAP_REBIND_NONE &&
                    ((unsigned)value >> 16) == km->timing_token) select_timing(km,-1);
            return;
        case 5:
            if (km->rebind_target == SC_KEYMAP_REBIND_NONE) {
                switch_profile(km, (size_t) value, screen, controller);
            }
            return;
    }
    if (!km->edit_mode || km->rebind_target != SC_KEYMAP_REBIND_NONE) {
        return;
    }
    switch (command) {
        case 14: {
            char name[SC_KEYMAP_PROFILE_NAME_LEN];
            struct sc_keymap_profile *profile = &km->profiles[km->current_profile];
            memcpy(name, profile->name, sizeof(name));
            char id[33];
            memcpy(id, profile->id, sizeof(id));
            profile_init_defaults(profile, name, true);
            memcpy(profile->id, id, sizeof(id));
            sync_profile_to_working(km);
            break;
        }
        case 15:
            if (km->profile_count > 1) {
                size_t idx = km->current_profile;
                memmove(&km->profiles[idx], &km->profiles[idx + 1],
                        (km->profile_count - idx - 1) * sizeof(km->profiles[0]));
                --km->profile_count;
                km->current_profile = MIN(idx, km->profile_count - 1);
                sync_profile_to_working(km);
                sc_keymap_save(km);
            }
            break;
        case 16: km->rename_buf[0] = '\0'; break;
        case 17: { // One UTF-8 byte from the sidebar's name editor
            size_t n = strlen(km->rename_buf);
            if (n + 1 < sizeof(km->rename_buf) && value >= 32 && value <= 255
                    && value != '[' && value != ']') {
                km->rename_buf[n] = (char) value;
                km->rename_buf[n + 1] = '\0';
            }
            break;
        }
        case 18: {
            if (!km->rename_buf[0]) return;
            for (size_t i = 0; i < km->profile_count; ++i) {
                if (!strcmp(km->profiles[i].name, km->rename_buf)) return;
            }
            if (value) {
                if (km->profile_count == SC_KEYMAP_MAX_PROFILES) return;
                sync_working_to_profile(km);
                struct sc_keymap_profile *src = &km->profiles[km->current_profile];
                km->current_profile = km->profile_count++;
                struct sc_keymap_profile *dest = &km->profiles[km->current_profile];
                if (value == 2) {
                    copy_layout(dest, src, km->rename_buf);
                } else {
                    profile_init_defaults(dest, km->rename_buf, !km->per_app);
                    if (km->per_app) {
                        dest->button_count = 0;
                        dest->joy.enabled = false;
                    }
                }
                sync_profile_to_working(km);
            } else {
                memcpy(km->profiles[km->current_profile].name, km->rename_buf,
                       sizeof(km->rename_buf));
            }
            sc_keymap_save(km);
            break;
        }
    }
}

static bool
mouse_key(struct sc_keymap *km, struct sc_screen *screen, struct sc_controller *controller,
          SDL_Keycode key, bool down) {
    SDL_KeyboardEvent event = {.type = down ? SDL_EVENT_KEY_DOWN : SDL_EVENT_KEY_UP, .key = key};
    return sc_keymap_handle_key(km, &event, screen, controller);
}

bool
sc_keymap_handle_mouse_button(struct sc_keymap *km,
                              const SDL_MouseButtonEvent *event,
                              struct sc_screen *screen,
                              struct sc_controller *controller) {
    if (km->sequence_open) return true;
    float scale = sc_sdl_get_window_pixel_density(screen->window);
    float rx = event->x * scale;
    float ry = event->y * scale;
    bool down = event->type == SDL_EVENT_MOUSE_BUTTON_DOWN;

    if (km->confirm_discard) {
        if (host_discard(km) || event->button != SDL_BUTTON_LEFT) return true;
        struct discard_layout box = discard_layout(screen, scale);
        int hit = pt_in_rect(rx, ry, box.keep) ? 1 : pt_in_rect(rx, ry, box.discard) ? 2 : 0;
        if (down) {
            km->discard_key = 0;
            km->discard_pressed = hit;
            km->discard_focused = hit == 2;
        } else {
            if (hit && hit == km->discard_pressed) resolve_discard(km, screen, hit == 2);
            km->discard_pressed = 0;
            km->discard_focused = false;
        }
        return true;
    }
    if (km->suspended && km->edit_mode) return true;
    if (!event->button || event->button > 32) return false;
    SDL_Keycode mouse = event->button == SDL_BUTTON_RIGHT ? SC_KEYMAP_MOUSE_RIGHT
                      : event->button == SDL_BUTTON_MIDDLE ? SC_KEYMAP_MOUSE_MIDDLE
                      : UINT32_C(0x80000000) | event->button;
    uint32_t mask = UINT32_C(1) << (event->button - 1);
    if (down) {
        km->look_buttons &= ~mask; // recover after focus loss with a missing UP
    } else if (km->look_buttons & mask) {
        km->look_buttons &= ~mask;
        if (!km->edit_mode && controller)
            mouse_key(km, screen, controller, mouse, false);
        return true;
    }

    if (km->edit_mode && km->drag_target != SC_KEYMAP_DRAG_NONE &&
            event->button != SDL_BUTTON_LEFT) return true;
    // Capture the entire binding click before hit-testing, delete, or drag.
    // In particular, a double-click's final UP must not create a second key.
    if (event->button == km->captured_mouse_button) {
        km->captured_mouse_button = 0;
        if (!down) return true;
    }
    if (km->edit_mode && down && event->button == SDL_BUTTON_LEFT &&
            click_editor(km, screen, rx, ry, scale)) return true;
    if (km->edit_mode && km->rebind_target != SC_KEYMAP_REBIND_NONE) {
        if (!down) return true;
        // Left clicks belong to the canvas. The palette has a dedicated LMB tool.
        if (km->docked && mouse == SC_KEYMAP_MOUSE_LEFT) {
            km->captured_mouse_button = SDL_BUTTON_LEFT;
            return true;
        }
        finish_binding(km, mouse);
        km->captured_mouse_button = event->button;
        return true;
    }

    bool playing = !km->edit_mode && km->active && controller
                && !screen->paused && !screen->disconnected;

    // 2. Top-Right Floating Toolbar & Quick Profile Dropdown
    if (!km->docked && !km->edit_mode && !km->aim.look_active && screen->video) {
        struct ui_toolbar_rects tb = get_toolbar_rects(km, screen, scale);
        if (!km->toolbar_collapsed && km->toolbar_dropdown_open) {
            SDL_FRect list_rect = {
                tb.btn_profile.x,
                tb.bar.y + tb.bar.h + 4.0f * scale,
                tb.btn_profile.w + 36.0f * scale,
                tb.item_h * (float) km->profile_count,
            };
            if (pt_in_rect(rx, ry, list_rect)) {
                if (down && event->button == SDL_BUTTON_LEFT) {
                    size_t idx = (size_t) ((ry - list_rect.y) / tb.item_h);
                    if (idx < km->profile_count) {
                        switch_profile(km, idx, screen, controller);
                    }
                    km->toolbar_dropdown_open = false;
                }
                return true;
            }
        }

        if (pt_in_rect(rx, ry, tb.bar)) {
            if (down && event->button == SDL_BUTTON_LEFT) {
                if (pt_in_rect(rx, ry, tb.btn_collapse)) {
                    km->toolbar_collapsed = !km->toolbar_collapsed;
                    km->toolbar_dropdown_open = false;
                } else if (!km->toolbar_collapsed) {
                    if (pt_in_rect(rx, ry, tb.btn_profile)) {
                        km->toolbar_dropdown_open = !km->toolbar_dropdown_open;
                    } else if (pt_in_rect(rx, ry, tb.btn_edit)) {
                        sc_keymap_set_edit_mode(km, true, screen, controller);
                    } else if (pt_in_rect(rx, ry, tb.btn_toggle)) {
                        km->toolbar_dropdown_open = false;
                        sc_keymap_set_active(km, !km->active, screen, controller);
                    } else if (pt_in_rect(rx, ry, tb.btn_hints)) {
                        km->toolbar_dropdown_open = false;
                        km->show_overlay = !km->show_overlay;
                    } else if (pt_in_rect(rx, ry, tb.btn_fill)) {
                        km->toolbar_dropdown_open = false;
                        sc_screen_toggle_stretch(screen);
                    }
                }
            }
            return true;
        }

        if (km->toolbar_dropdown_open && down) {
            km->toolbar_dropdown_open = false;
            return true;
        }
    }
    if (playing) {
        // A click started outside View belongs to scrcpy, including its UP.
        if (!down) return false;
        bool primary = mouse == SC_KEYMAP_MOUSE_LEFT || mouse == SC_KEYMAP_MOUSE_RIGHT;
        bool toggle = km->aim.enabled && mouse == km->aim.toggle_key;
        bool direct = false;
        if (primary) {
            for (size_t i = 0; i < km->button_count; ++i)
                if (km->buttons[i].key == mouse && km->buttons[i].direct_mouse) direct = true;
        }
        if (direct || toggle || km->aim.look_active || (!primary && count_key_occurrences(km, mouse))) {
            km->look_buttons |= mask;
            mouse_key(km, screen, controller, mouse, true);
            return true;
        }
    }

    if (!km->edit_mode) {
        return false;
    }

    if (!down && event->button == SDL_BUTTON_LEFT && km->drag_target == SC_KEYMAP_DRAG_SLIDER) {
        km->drag_target = SC_KEYMAP_DRAG_NONE;
        return true;
    }
    if (!down && km->ignore_next_mouse_up) {
        km->ignore_next_mouse_up = false;
        km->drag_target = SC_KEYMAP_DRAG_NONE;
        km->drag_index = -1;
        km->drag_moved = false;
        return true;
    }

    // 3. Edit Mode: Panel & Dropdown
    struct ui_panel_rects p = get_panel_rects(km, screen, scale);
    if (km->dropdown_open) {
        size_t total_rows = km->profile_count
            + (km->profile_count < SC_KEYMAP_MAX_PROFILES ? 1 : 0);
        float lw = p.dropdown_btn.w + p.btn_rename.w + 6.0f * scale;
        SDL_FRect list_rect = {
            p.dropdown_btn.x,
            p.dropdown_btn.y + p.dropdown_btn.h + 4.0f * scale,
            lw,
            p.dropdown_item_h * (float) total_rows,
        };
        if (pt_in_rect(rx, ry, list_rect)) {
            if (down && event->button == SDL_BUTTON_LEFT) {
                size_t row = (size_t) ((ry - list_rect.y) / p.dropdown_item_h);
                if (row < km->profile_count) {
                    // Check delete 'x' icon on the right side of the row
                    SDL_FRect del_r = {
                        list_rect.x + lw - 26.0f * scale,
                        list_rect.y + (float) row * p.dropdown_item_h,
                        26.0f * scale,
                        p.dropdown_item_h,
                    };
                    if (km->profile_count > 1 && pt_in_rect(rx, ry, del_r)) {
                        memmove(&km->profiles[row], &km->profiles[row + 1],
                                (km->profile_count - row - 1) * sizeof(km->profiles[0]));
                        --km->profile_count;
                        if (km->current_profile >= km->profile_count) {
                            km->current_profile = km->profile_count - 1;
                        }
                        sync_profile_to_working(km);
                        sc_keymap_save(km);
                    } else {
                        switch_profile(km, row, screen, controller);
                        km->dropdown_open = false;
                    }
                } else if (row == km->profile_count
                           && km->profile_count < SC_KEYMAP_MAX_PROFILES) {
                    // "+ New Game"
                    sync_working_to_profile(km);
                    size_t idx = km->profile_count++;
                    char pname[SC_KEYMAP_PROFILE_NAME_LEN];
                    snprintf(pname, sizeof(pname), "Game %u", (unsigned) (idx + 1));
                    profile_init_defaults(&km->profiles[idx], pname, true);
                    km->current_profile = idx;
                    sync_profile_to_working(km);
                    sc_keymap_save(km);
                    km->dropdown_open = false;
                    // Immediately start inline rename so user can type the game name!
                    km->renaming_profile = true;
                    snprintf(km->rename_buf, sizeof(km->rename_buf), "%s", pname);
                    update_ime_bypass(km, screen);
                }
                km->ignore_next_mouse_up = true;
            }
            return true;
        }
    }

    if (!km->docked && km->drag_target == SC_KEYMAP_DRAG_NONE && pt_in_rect(rx, ry, p.panel)) {
        if (down && event->button == SDL_BUTTON_LEFT) {
            km->ignore_next_mouse_up = true;

            if (pt_in_rect(rx, ry, p.btn_flip)) {
                commit_rename(km);
                km->dropdown_open = false;
                km->panel_on_left = !km->panel_on_left;
                return true;
            }
            if (pt_in_rect(rx, ry, p.btn_rename)) {
                km->dropdown_open = false;
                if (km->renaming_profile) {
                    commit_rename(km);
                } else {
                    km->renaming_profile = true;
                    snprintf(km->rename_buf, sizeof(km->rename_buf), "%s",
                             km->profiles[km->current_profile].name);
                }
                update_ime_bypass(km, screen);
                return true;
            }
            commit_rename(km);
            update_ime_bypass(km, screen);

            if (pt_in_rect(rx, ry, p.dropdown_btn)) {
                km->dropdown_open = !km->dropdown_open;
                return true;
            }
            km->dropdown_open = false;

            if (pt_in_rect(rx, ry, p.tool_click)) {
                add_new_button_at(km, 0.45f, 0.50f);
            } else if (pt_in_rect(rx, ry, p.tool_wasd)) {
                km->joy.enabled = !km->joy.enabled;
            } else if (pt_in_rect(rx, ry, p.tool_view)) {
                km->aim.enabled = !km->aim.enabled;
            } else if (pt_in_rect(rx, ry, p.btn_joy_dec)) {
                km->joy.radius = clampf(km->joy.radius - 0.015f, 0.05f, 0.38f);
            } else if (pt_in_rect(rx, ry, p.btn_joy_inc)) {
                km->joy.radius = clampf(km->joy.radius + 0.015f, 0.05f, 0.38f);
            } else if (pt_in_rect(rx, ry, p.btn_aim_key)) {
                km->rebind_target = SC_KEYMAP_REBIND_AIM_KEY;
                km->rebind_index = -1;
            } else if (pt_in_rect(rx, ry, p.btn_sens_dec)) {
                km->aim.sensitivity_y = km->aim.sensitivity = clampf(km->aim.sensitivity - 0.2f, 0.2f, 4.0f);
            } else if (pt_in_rect(rx, ry, p.btn_sens_inc)) {
                km->aim.sensitivity_y = km->aim.sensitivity = clampf(km->aim.sensitivity + 0.2f, 0.2f, 4.0f);
            } else if (pt_in_rect(rx, ry, p.chk_hints)) {
                km->show_overlay = !km->show_overlay;
            } else if (pt_in_rect(rx, ry, p.chk_active)) {
                km->active = !km->active;
            } else if (pt_in_rect(rx, ry, p.btn_restore)) {
                char saved_name[SC_KEYMAP_PROFILE_NAME_LEN];
                snprintf(saved_name, sizeof(saved_name), "%s",
                         km->profiles[km->current_profile].name);
                profile_init_defaults(&km->profiles[km->current_profile],
                                      saved_name, true);
                sync_profile_to_working(km);
            } else if (pt_in_rect(rx, ry, p.btn_save)) {
                sc_keymap_set_edit_mode(km, false, screen, controller);
            }
        }
        return true;
    }

    // 4. Edit Mode: Right-click deletes button
    if (event->button == SDL_BUTTON_RIGHT) {
        if (down) {
            km->ignore_next_mouse_up = true;
            commit_rename(km);
            int idx = hit_test_button(km, screen, rx, ry, scale);
            if (idx >= 0) delete_button(km, (size_t) idx);
        }
        return true;
    }

    if (event->button != SDL_BUTTON_LEFT) {
        return true;
    }

    float btn_r = SC_KEYMAP_BTN_RADIUS_PX * scale;

    if (down) {
        km->dropdown_open = false;
        commit_rename(km);

        struct key_label labels[SC_KEYMAP_MAX_BUTTONS];
        layout_keys(km, screen, scale, labels);
        for (int i = (int) km->button_count - 1; i >= 0; --i) {
            if (pt_in_rect(rx, ry, label_close_rect(&labels[i], scale))) {
                delete_button(km, (size_t) i);
                km->ignore_next_mouse_up = true;
                return true;
            }
        }
        if (km->camera.enabled) {
            float x,y;
            frame_norm_to_renderer(screen,km->camera.nx,km->camera.ny,&x,&y);
            if (pt_in_rect(rx,ry,get_close_badge_rect(x,y,38*scale,scale))) {
                select_timing(km,-1);
                km->camera.enabled = false;
                km->ignore_next_mouse_up = true;
                return true;
            }
        }
        if (km->joy.enabled) {
            float jx, jy;
            frame_norm_to_renderer(screen, km->joy.nx, km->joy.ny, &jx, &jy);
            float jr = joystick_pixel_radius(km, screen);
            if (pt_in_rect(rx, ry, get_close_badge_rect(jx, jy, jr, scale))) {
                select_timing(km,-1);
                km->joy.enabled = false;
                km->ignore_next_mouse_up = true;
                return true;
            }
            if (pt_in_rect(rx, ry, get_joy_resize_handle_rect(jx, jy, jr, scale))) {
                km->drag_target = SC_KEYMAP_DRAG_JOYSTICK_RESIZE;
                km->drag_start_wx = event->x;
                km->drag_start_wy = event->y;
                km->drag_moved = true;
                return true;
            }
        }
        if (km->aim.enabled) {
            float ax, ay;
            frame_norm_to_renderer(screen, km->aim.nx, km->aim.ny, &ax, &ay);
            if (pt_in_rect(rx, ry, get_close_badge_rect(ax, ay, btn_r * 1.25f, scale))) {
                select_timing(km,-1);
                km->aim.enabled = false;
                km->ignore_next_mouse_up = true;
                return true;
            }
        }
        float nx, ny;
        if (!window_to_frame_norm(screen, event->x, event->y, &nx, &ny)) {
            return true;
        }

        km->drag_start_wx = event->x;
        km->drag_start_wy = event->y;
        km->drag_moved = false;

        select_timing(km,-1);
        int btn_idx = hit_test_button(km, screen, rx, ry, scale);
        if (btn_idx >= 0) {
            km->drag_target = SC_KEYMAP_DRAG_BUTTON;
            km->drag_index = btn_idx;
            // A displaced label snaps to the cursor only once dragging starts.
            km->drag_offset_nx = 0;
            km->drag_offset_ny = 0;
        } else if (km->camera.enabled &&
                   hit_test_circle(screen,km->camera.nx,km->camera.ny,rx,ry,38*scale)) {
            km->drag_target = SC_KEYMAP_DRAG_CAMERA;
            km->drag_offset_nx = km->camera.nx - nx;
            km->drag_offset_ny = km->camera.ny - ny;
        } else if (km->aim.enabled
                   && hit_test_circle(screen, km->aim.nx, km->aim.ny, rx, ry, btn_r * 1.3f)) {
            km->drag_target = SC_KEYMAP_DRAG_AIM;
            km->drag_offset_nx = km->aim.nx - nx;
            km->drag_offset_ny = km->aim.ny - ny;
        } else if (km->joy.enabled
                   && hit_test_circle(screen, km->joy.nx, km->joy.ny, rx, ry,
                                      joystick_pixel_radius(km, screen))) {
            km->drag_target = SC_KEYMAP_DRAG_JOYSTICK;
            km->drag_offset_nx = km->joy.nx - nx;
            km->drag_offset_ny = km->joy.ny - ny;
        } else if (km->button_count < SC_KEYMAP_MAX_BUTTONS &&
                   sc_screen_content_contains(screen,event->x,event->y)) {
            km->drag_target = SC_KEYMAP_DRAG_RECORD;
            km->sample_interval = 4;
            km->recording_idle = false;
            km->recording = (struct sc_keymap_button){
                .nx=nx, .ny=ny, .end_x=nx, .end_y=ny, .action=SC_MAP_SWIPE,
                .started=event_ms(event->timestamp)
            };
        }
        return true;
    }

    // A click creates a touch point. Only commit a swipe after crossing the
    // drag threshold, even if SDL coalesced all motion before button-up.
    if (km->drag_target == SC_KEYMAP_DRAG_RECORD) {
        float nx, ny;
        if (window_to_frame_norm(screen,event->x,event->y,&nx,&ny) &&
                km->button_count < SC_KEYMAP_MAX_BUTTONS) {
            struct sc_keymap_button *b = &km->recording;
            if (km->drag_moved || hypotf(event->x-km->drag_start_wx,
                                        event->y-km->drag_start_wy) > SC_KEYMAP_DRAG_THRESHOLD_PX) {
                // With no intermediate motion, use the entire press duration.
                if (!b->sample_count) km->recording_idle = false;
                record_move(km,nx,ny,event->timestamp);
                --b->sample_count; // endpoint is already stored separately
                add_new_button_at(km,b->nx,b->ny);
                km->buttons[km->rebind_index] = *b;
            } else if (event->clicks == 2 || km->docked) {
                add_new_button_at(km,b->nx,b->ny);
            }
        }
    } else if (km->drag_target == SC_KEYMAP_DRAG_BUTTON) {
        select_timing(km, km->drag_index);
    } else if (km->drag_target != SC_KEYMAP_DRAG_NONE) {
        select_timing(km,-1);
        km->selected_tool = km->drag_target == SC_KEYMAP_DRAG_JOYSTICK_RESIZE
            ? SC_KEYMAP_DRAG_JOYSTICK : km->drag_target;
    }
    if (!km->drag_moved && event->clicks == 2) {
        if (km->drag_target == SC_KEYMAP_DRAG_BUTTON && km->drag_index >= 0 &&
                (size_t)km->drag_index < km->button_count && !km->buttons[km->drag_index].direct_mouse) {
            km->rebind_target = SC_KEYMAP_REBIND_BUTTON;
            km->rebind_index = km->drag_index;
            km->rebind_is_new = false;
        } else if (km->drag_target == SC_KEYMAP_DRAG_JOYSTICK) {
            float x, y;
            frame_norm_to_renderer(screen, km->joy.nx, km->joy.ny, &x, &y);
            float dx = rx - x, dy = ry - y;
            if (hypotf(dx, dy) > joystick_pixel_radius(km, screen) * .34f) {
                km->rebind_target = SC_KEYMAP_REBIND_DIRECTION;
                km->rebind_index = fabsf(dx) > fabsf(dy) ? (dx < 0 ? 1 : 3) : (dy < 0 ? 0 : 2);
            }
        } else if (km->drag_target == SC_KEYMAP_DRAG_AIM) {
            km->rebind_target = SC_KEYMAP_REBIND_AIM_KEY;
        }
    }

    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_index = -1;
    km->drag_moved = false;
    return true;
}

bool
sc_keymap_handle_mouse_motion(struct sc_keymap *km,
                              const SDL_MouseMotionEvent *event,
                              struct sc_screen *screen,
                              struct sc_controller *controller) {
    if (km->edit_mode && (km->suspended || km->confirm_discard)) return true;
    if (!km->edit_mode && km->active && km->aim.look_active && controller
            && !screen->paused && !screen->disconnected) {
        if (!screen->frame_size.width || !screen->frame_size.height) {
            return true;
        }
        if (!event->xrel && !event->yrel) return true;

        if (!km->aim.touch_down) {
            km->aim.cur_nx = km->aim.nx;
            km->aim.cur_ny = km->aim.ny;
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_AIM,
                       AMOTION_EVENT_ACTION_DOWN, km->aim.cur_nx, km->aim.cur_ny);
            km->aim.touch_down = true;
        }

        float fnx = event->xrel * km->aim.sensitivity;
        float fny = event->yrel * km->aim.sensitivity_y;
        frame_delta(screen, &fnx, &fny);
        fnx /= screen->frame_size.width;
        fny /= screen->frame_size.height;

        float next_nx = km->aim.cur_nx + fnx;
        float next_ny = km->aim.cur_ny + fny;

        // Always allow some movement around an aim point near a screen edge.
        float left = MIN(.08f, km->aim.nx - .04f);
        float right = MAX(.92f, km->aim.nx + .04f);
        float top = MIN(.12f, km->aim.ny - .04f);
        float bottom = MAX(.88f, km->aim.ny + .04f);
        if (next_nx < left || next_nx > right || next_ny < top || next_ny > bottom) {
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_AIM,
                       AMOTION_EVENT_ACTION_UP, km->aim.cur_nx, km->aim.cur_ny);
            km->aim.cur_nx = km->aim.nx;
            km->aim.cur_ny = km->aim.ny;
            send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_AIM,
                       AMOTION_EVENT_ACTION_DOWN, km->aim.cur_nx, km->aim.cur_ny);
            next_nx = clampf(km->aim.cur_nx + fnx, left, right);
            next_ny = clampf(km->aim.cur_ny + fny, top, bottom);
        }

        km->aim.cur_nx = next_nx;
        km->aim.cur_ny = next_ny;
        send_touch(controller, screen->frame_size, SC_POINTER_ID_KEYMAP_AIM,
                   AMOTION_EVENT_ACTION_MOVE, km->aim.cur_nx, km->aim.cur_ny);
        return true;
    }

    if (!km->edit_mode) {
        // If View was released mid-click, keep the rest of that drag local.
        return (km->look_buttons & event->state) != 0;
    }

    if (km->drag_target == SC_KEYMAP_DRAG_NONE) {
        return true;
    }

    if (km->drag_target == SC_KEYMAP_DRAG_SLIDER) {
        float s = sc_sdl_get_window_pixel_density(screen->window);
        struct editor_box box = editor_box(km,screen,s);
        adjust_value(km,&box,km->slider_row,event->x*s,s,0);
        return true;
    }

    if (km->drag_target == SC_KEYMAP_DRAG_JOYSTICK_RESIZE) {
        float scale = sc_sdl_get_window_pixel_density(screen->window);
        float rx = event->x * scale;
        float ry = event->y * scale;
        float jx, jy;
        frame_norm_to_renderer(screen, km->joy.nx, km->joy.ny, &jx, &jy);
        float dist = sqrtf((rx - jx) * (rx - jx) + (ry - jy) * (ry - jy));
        float min_dim = MIN(screen->rect.w, screen->rect.h);
        if (min_dim > 1.0f) {
            km->joy.radius = clampf(dist / min_dim, 0.05f, 0.38f);
        }
        return true;
    }

    float dx = event->x - km->drag_start_wx;
    float dy = event->y - km->drag_start_wy;
    if (dx * dx + dy * dy > SC_KEYMAP_DRAG_THRESHOLD_PX * SC_KEYMAP_DRAG_THRESHOLD_PX) {
        km->drag_moved = true;
    }

    float nx, ny;
    if (!window_to_frame_norm(screen, event->x, event->y, &nx, &ny)) {
        return true;
    }

    if (!km->drag_moved && km->drag_target != SC_KEYMAP_DRAG_RECORD) return true;
    switch (km->drag_target) {
        case SC_KEYMAP_DRAG_JOYSTICK:
            km->joy.nx = clampf(nx + km->drag_offset_nx, 0.02f, 0.98f);
            km->joy.ny = clampf(ny + km->drag_offset_ny, 0.02f, 0.98f);
            break;
        case SC_KEYMAP_DRAG_AIM:
            km->aim.nx = clampf(nx + km->drag_offset_nx, 0.05f, 0.95f);
            km->aim.ny = clampf(ny + km->drag_offset_ny, 0.05f, 0.95f);
            break;
        case SC_KEYMAP_DRAG_CAMERA:
            km->camera.nx = clampf(nx + km->drag_offset_nx,.05f,.95f);
            km->camera.ny = clampf(ny + km->drag_offset_ny,.05f,.95f);
            break;
        case SC_KEYMAP_DRAG_RECORD:
            record_move(km,nx,ny,event->timestamp);
            break;
        case SC_KEYMAP_DRAG_BUTTON:
            if (km->drag_index >= 0 && (size_t)km->drag_index < km->button_count) {
                if (km->buttons[km->drag_index].action == SC_MAP_SWIPE) {
                    move_swipe(&km->buttons[km->drag_index],nx,ny);
                    break;
                }
                km->buttons[km->drag_index].nx = clampf(nx + km->drag_offset_nx, 0.02f, 0.98f);
                km->buttons[km->drag_index].ny = clampf(ny + km->drag_offset_ny, 0.02f, 0.98f);
            }
            break;
        default:
            break;
    }

    return true;
}

bool
sc_keymap_handle_mouse_wheel(struct sc_keymap *km,
                             const SDL_MouseWheelEvent *event,
                             struct sc_screen *screen) {
    if (km->sequence_open || (km->suspended && km->edit_mode)) return true;
    if (km->confirm_discard) return true;
    if (!event->x && !event->y) return km->edit_mode;
    float sign = event->direction == SDL_MOUSEWHEEL_FLIPPED ? -1.f : 1.f;
    SDL_Keycode key = fabsf(event->y) >= fabsf(event->x)
        ? (event->y * sign > 0 ? SC_KEYMAP_WHEEL_UP : SC_KEYMAP_WHEEL_DOWN)
        : (event->x * sign > 0 ? SC_KEYMAP_WHEEL_RIGHT : SC_KEYMAP_WHEEL_LEFT);
    if (!km->edit_mode) {
        if (!km->active || !count_key_occurrences(km, key)) return false;
        if (!mouse_key(km, screen, screen->controller, key, true)) return false;
        mouse_key(km, screen, screen->controller, key, false);
        return true;
    }
    if (km->rebind_target != SC_KEYMAP_REBIND_NONE) {
        finish_binding(km, key);
        return true;
    }

    float scale = sc_sdl_get_window_pixel_density(screen->window);
    float rx = event->mouse_x * scale;
    float ry = event->mouse_y * scale;
    if (km->joy.enabled
            && hit_test_circle(screen, km->joy.nx, km->joy.ny, rx, ry,
                               joystick_pixel_radius(km, screen))) {
        km->joy.radius = clampf(km->joy.radius + event->y * 0.01f, 0.05f, 0.38f);
    }
    return true;
}

// --- Modern Vector & Typography Rendering Helpers ---

static void
ensure_ttf(struct sc_keymap *km, SDL_Renderer *renderer, float scale) {
    if (km->ttf_attempted) {
        return;
    }
    km->ttf_attempted = true;

    if (!TTF_Init()) {
        LOGW("TTF_Init failed: %s", SDL_GetError());
        return;
    }
    km->text_engine = TTF_CreateRendererTextEngine(renderer);
    if (!km->text_engine) {
        LOGW("TTF_CreateRendererTextEngine failed: %s", SDL_GetError());
        return;
    }

    const char *candidates[] = {
        "C:\\Windows\\Fonts\\seguisb.ttf",
        "C:\\Windows\\Fonts\\segoeui.ttf",
        "C:\\Windows\\Fonts\\arial.ttf",
    };
    const char *font_path = NULL;
    for (size_t i = 0; i < ARRAY_LEN(candidates); ++i) {
        FILE *f = fopen(candidates[i], "rb");
        if (f) {
            fclose(f);
            font_path = candidates[i];
            break;
        }
    }
    if (font_path) {
        km->font_sm = TTF_OpenFont(font_path, 12.0f * scale);
        km->font_md = TTF_OpenFont(font_path, 14.0f * scale);
        km->font_lg = TTF_OpenFont(font_path, 16.0f * scale);
    }
}

static void
fill_circle_geom(SDL_Renderer *renderer, float cx, float cy, float r,
                 uint8_t cr, uint8_t cg, uint8_t cb, uint8_t ca) {
    const int segs = 32;
    SDL_Vertex verts[33];
    int indices[32 * 3];
    SDL_FColor col = { cr / 255.0f, cg / 255.0f, cb / 255.0f, ca / 255.0f };

    verts[0].position = (SDL_FPoint){ cx, cy };
    verts[0].color = col;
    verts[0].tex_coord = (SDL_FPoint){ 0, 0 };

    for (int i = 0; i < segs; ++i) {
        float a = (float) i * (2.0f * 3.14159265f / (float) segs);
        verts[i + 1].position = (SDL_FPoint){ cx + cosf(a) * r, cy + sinf(a) * r };
        verts[i + 1].color = col;
        verts[i + 1].tex_coord = (SDL_FPoint){ 0, 0 };

        indices[i * 3 + 0] = 0;
        indices[i * 3 + 1] = i + 1;
        indices[i * 3 + 2] = (i + 1 == segs) ? 1 : (i + 2);
    }
    SDL_RenderGeometry(renderer, NULL, verts, segs + 1, indices, segs * 3);
}

static void
fill_rounded_rect(SDL_Renderer *renderer, SDL_FRect rect, float radius,
                  uint8_t cr, uint8_t cg, uint8_t cb, uint8_t ca) {
    float r = MIN(radius, MIN(rect.w, rect.h) * 0.5f);
    if (r <= 1.0f) {
        SDL_SetRenderDrawColor(renderer, cr, cg, cb, ca);
        SDL_RenderFillRect(renderer, &rect);
        return;
    }

    const int arc = 6; // per corner
    const int total_pts = 4 * (arc + 1);
    SDL_Vertex verts[1 + 4 * 7];
    int indices[4 * 7 * 3];
    SDL_FColor col = { cr / 255.0f, cg / 255.0f, cb / 255.0f, ca / 255.0f };

    verts[0].position = (SDL_FPoint){ rect.x + rect.w * 0.5f, rect.y + rect.h * 0.5f };
    verts[0].color = col;
    verts[0].tex_coord = (SDL_FPoint){ 0, 0 };

    float cxs[4] = {
        rect.x + rect.w - r,
        rect.x + rect.w - r,
        rect.x + r,
        rect.x + r,
    };
    float cys[4] = {
        rect.y + r,
        rect.y + rect.h - r,
        rect.y + rect.h - r,
        rect.y + r,
    };
    float start_a[4] = { -1.5707963f, 0.0f, 1.5707963f, 3.1415926f };

    int v = 1;
    for (int c = 0; c < 4; ++c) {
        for (int i = 0; i <= arc; ++i) {
            float a = start_a[c] + (1.5707963f * (float) i / (float) arc);
            verts[v].position = (SDL_FPoint){ cxs[c] + cosf(a) * r, cys[c] + sinf(a) * r };
            verts[v].color = col;
            verts[v].tex_coord = (SDL_FPoint){ 0, 0 };
            ++v;
        }
    }

    for (int i = 0; i < total_pts; ++i) {
        indices[i * 3 + 0] = 0;
        indices[i * 3 + 1] = i + 1;
        indices[i * 3 + 2] = (i + 1 == total_pts) ? 1 : (i + 2);
    }

    SDL_RenderGeometry(renderer, NULL, verts, 1 + total_pts, indices, total_pts * 3);
}

static void
draw_rounded_rect(SDL_Renderer *renderer, SDL_FRect rect, float radius,
                  uint8_t cr, uint8_t cg, uint8_t cb, uint8_t ca) {
    float r = MIN(radius, MIN(rect.w, rect.h) * 0.5f);
    if (r <= 1.0f) {
        SDL_SetRenderDrawColor(renderer, cr, cg, cb, ca);
        SDL_RenderRect(renderer, &rect);
        return;
    }

    const int arc = 6;
    SDL_FPoint pts[4 * 7 + 1];
    float cxs[4] = { rect.x + rect.w - r, rect.x + rect.w - r, rect.x + r, rect.x + r };
    float cys[4] = { rect.y + r, rect.y + rect.h - r, rect.y + rect.h - r, rect.y + r };
    float start_a[4] = { -1.5707963f, 0.0f, 1.5707963f, 3.1415926f };

    int n = 0;
    for (int c = 0; c < 4; ++c) {
        for (int i = 0; i <= arc; ++i) {
            float a = start_a[c] + (1.5707963f * (float) i / (float) arc);
            pts[n++] = (SDL_FPoint){ cxs[c] + cosf(a) * r, cys[c] + sinf(a) * r };
        }
    }
    pts[n++] = pts[0];
    SDL_SetRenderDrawColor(renderer, cr, cg, cb, ca);
    SDL_RenderLines(renderer, pts, n);
}

static void
draw_circle_outline(SDL_Renderer *renderer, float cx, float cy, float r) {
    const int segments = 36;
    SDL_FPoint pts[37];
    for (int i = 0; i <= segments; ++i) {
        float angle = (float) i * (2.0f * 3.14159265f / (float) segments);
        pts[i].x = cx + cosf(angle) * r;
        pts[i].y = cy + sinf(angle) * r;
    }
    SDL_RenderLines(renderer, pts, segments + 1);
}

static void
format_key_label(SDL_Keycode key, char *buf, size_t buf_size) {
    if (key == SDLK_UNKNOWN) {
        snprintf(buf, buf_size, "?");
        return;
    }
    switch (key) {
        case SC_KEYMAP_MOUSE_LEFT:  snprintf(buf, buf_size, "LMB"); return;
        case SC_KEYMAP_MOUSE_RIGHT: snprintf(buf, buf_size, "RMB"); return;
        case SC_KEYMAP_MOUSE_MIDDLE: snprintf(buf, buf_size, "MMB"); return;
        case SC_KEYMAP_WHEEL_UP: snprintf(buf, buf_size, "WhUp"); return;
        case SC_KEYMAP_WHEEL_DOWN: snprintf(buf, buf_size, "WhDn"); return;
        case SC_KEYMAP_WHEEL_LEFT: snprintf(buf, buf_size, "WhLt"); return;
        case SC_KEYMAP_WHEEL_RIGHT: snprintf(buf, buf_size, "WhRt"); return;
        case SDLK_KP_ENTER: snprintf(buf, buf_size, "NEnt"); return;
        case SDLK_DELETE: snprintf(buf, buf_size, "Del"); return;
        case SDLK_PAGEUP: snprintf(buf, buf_size, "PgUp"); return;
        case SDLK_PAGEDOWN: snprintf(buf, buf_size, "PgDn"); return;
        case SDLK_LGUI: snprintf(buf, buf_size, "WinL"); return;
        case SDLK_RGUI: snprintf(buf, buf_size, "WinR"); return;
        case SDLK_VOLUMEUP: snprintf(buf, buf_size, "Vol+"); return;
        case SDLK_VOLUMEDOWN: snprintf(buf, buf_size, "Vol-"); return;
        case SDLK_MEDIA_NEXT_TRACK: snprintf(buf, buf_size, "Next"); return;
        case SDLK_MEDIA_PREVIOUS_TRACK: snprintf(buf, buf_size, "Prev"); return;
        case SDLK_MEDIA_PLAY_PAUSE: snprintf(buf, buf_size, "P/P"); return;
        case SDLK_MEDIA_PLAY: snprintf(buf, buf_size, "Play"); return;
        case SDLK_MEDIA_PAUSE: snprintf(buf, buf_size, "M-Ps"); return;
        case SDLK_MEDIA_STOP: snprintf(buf, buf_size, "Stop"); return;
        case SDLK_AC_BACK: snprintf(buf, buf_size, "Web<"); return;
        case SDLK_AC_FORWARD: snprintf(buf, buf_size, "Web>"); return;
        case SDLK_PRINTSCREEN: snprintf(buf, buf_size, "PrtS"); return;
        case SDLK_NUMLOCKCLEAR: snprintf(buf, buf_size, "Num"); return;
        case SDLK_SPACE:     snprintf(buf, buf_size, "SPC"); return;
        case SDLK_GRAVE:     snprintf(buf, buf_size, "~");   return;
        case SDLK_LSHIFT:    snprintf(buf, buf_size, "LSH"); return;
        case SDLK_RSHIFT:    snprintf(buf, buf_size, "RSH"); return;
        case SDLK_LCTRL:     snprintf(buf, buf_size, "LCT"); return;
        case SDLK_RCTRL:     snprintf(buf, buf_size, "RCT"); return;
        case SDLK_LALT:      snprintf(buf, buf_size, "LAL"); return;
        case SDLK_RALT:      snprintf(buf, buf_size, "RAL"); return;
        case SDLK_RETURN:    snprintf(buf, buf_size, "ENT"); return;
        case SDLK_TAB:       snprintf(buf, buf_size, "TAB"); return;
        case SDLK_BACKSPACE: snprintf(buf, buf_size, "BSP"); return;
        case SDLK_ESCAPE:    snprintf(buf, buf_size, "ESC"); return;
        case SDLK_UP:        snprintf(buf, buf_size, "UP");  return;
        case SDLK_DOWN:      snprintf(buf, buf_size, "DN");  return;
        case SDLK_LEFT:      snprintf(buf, buf_size, "LT");  return;
        case SDLK_RIGHT:     snprintf(buf, buf_size, "RT");  return;
        default: break;
    }
    if (is_mouse(key)) {
        snprintf(buf, buf_size, "M%u", (unsigned) (key & 255));
        return;
    }
    const char *name = SDL_GetKeyName(key);
    if (name && !strncmp(name, "Keypad ", 7)) {
        snprintf(buf, buf_size, "N%.3s", name + 7);
        return;
    }
    if (!name || !name[0]) {
        snprintf(buf, buf_size, "#%u", (unsigned)key & 511u);
        return;
    }
    snprintf(buf, buf_size, "%.4s", name);
}

static void
draw_ui_text(struct sc_keymap *km, SDL_Renderer *renderer, TTF_Font *font,
             float cx, float cy, const char *text,
             uint8_t cr, uint8_t cg, uint8_t cb, uint8_t ca,
             float fallback_scale) {
    if (!text || !text[0]) {
        return;
    }
    if (km->text_engine && font) {
        TTF_Text *t = TTF_CreateText(km->text_engine, font, text, 0);
        if (t) {
            TTF_SetTextColor(t, cr, cg, cb, ca);
            int w = 0, h = 0;
            TTF_GetTextSize(t, &w, &h);
            TTF_DrawRendererText(t, cx - (float) w * 0.5f, cy - (float) h * 0.5f);
            TTF_DestroyText(t);
            return;
        }
    }
    SDL_SetRenderDrawColor(renderer, cr, cg, cb, ca);
    float len = (float) strlen(text);
    float old_sx = 1.0f, old_sy = 1.0f;
    SDL_GetRenderScale(renderer, &old_sx, &old_sy);
    SDL_SetRenderScale(renderer, fallback_scale, fallback_scale);
    SDL_RenderDebugText(renderer, (cx / fallback_scale) - len * 4.0f,
                        (cy / fallback_scale) - 4.0f, text);
    SDL_SetRenderScale(renderer, old_sx, old_sy);
}

static void
draw_panel_tool(struct sc_keymap *km, SDL_Renderer *renderer, SDL_FRect r,
                const char *icon_txt, const char *label, bool active_state,
                float scale, float text_scale) {
    if (active_state) {
        fill_rounded_rect(renderer, r, 9.0f * scale, 22, 48, 82, 235);
        draw_rounded_rect(renderer, r, 9.0f * scale, 14, 165, 233, 230);
    } else {
        fill_rounded_rect(renderer, r, 9.0f * scale, 24, 32, 48, 210);
        draw_rounded_rect(renderer, r, 9.0f * scale, 58, 72, 98, 190);
    }

    float icx = r.x + r.w * 0.5f;
    float icy = r.y + 16.0f * scale;
    fill_circle_geom(renderer, icx, icy, 10.0f * scale,
                     active_state ? 14 : 45,
                     active_state ? 165 : 55,
                     active_state ? 233 : 75, 55);
    SDL_SetRenderDrawColor(renderer, active_state ? 56 : 148,
                           active_state ? 189 : 163,
                           active_state ? 248 : 184, 235);
    draw_circle_outline(renderer, icx, icy, 10.0f * scale);
    draw_ui_text(km, renderer, km->font_sm, icx, icy, icon_txt,
                 240, 248, 255, 255, text_scale * 0.8f);
    draw_ui_text(km, renderer, km->font_sm, icx, r.y + r.h - 10.0f * scale,
                 label, 226, 232, 240, 245, text_scale * 0.8f);
}

static void
draw_toggle_switch(struct sc_keymap *km, SDL_Renderer *renderer, SDL_FRect row,
                   const char *label, bool on, float scale, float text_scale) {
    draw_ui_text(km, renderer, km->font_sm,
                 row.x + row.w * 0.36f, row.y + row.h * 0.5f,
                 label, 203, 213, 225, 245, text_scale * 0.82f);

    float sw_w = 34.0f * scale;
    float sw_h = 18.0f * scale;
    SDL_FRect track = {
        row.x + row.w - sw_w,
        row.y + (row.h - sw_h) * 0.5f,
        sw_w,
        sw_h,
    };
    if (on) {
        fill_rounded_rect(renderer, track, sw_h * 0.5f, 16, 185, 129, 240);
    } else {
        fill_rounded_rect(renderer, track, sw_h * 0.5f, 51, 65, 85, 220);
    }
    float thumb_x = on ? (track.x + track.w - sw_h * 0.5f) : (track.x + sw_h * 0.5f);
    fill_circle_geom(renderer, thumb_x, track.y + sw_h * 0.5f,
                     sw_h * 0.38f, 255, 255, 255, 255);
}

static int
count_key_occurrences(const struct sc_keymap *km, SDL_Keycode key) {
    if (key == SDLK_UNKNOWN) {
        return 0;
    }
    int count = km->camera.enabled && key >= SDLK_RIGHT && key <= SDLK_UP;
    for (size_t i = 0; i < km->button_count; ++i) {
        if (km->buttons[i].key == key) {
            ++count;
        }
    }
    if (km->joy.enabled) {
        if (km->joy.key_up == key)    ++count;
        if (km->joy.key_down == key)  ++count;
        if (km->joy.key_left == key)  ++count;
        if (km->joy.key_right == key) ++count;
    }
    if (km->aim.enabled && km->aim.toggle_key == key) {
        ++count;
    }
    return count;
}

// Alpha-only rounded masks are built once, then tinted by the SDL renderer.
// A soft edge keeps small keycaps smooth at fractional display scales.
static SDL_Texture *
make_mask(SDL_Renderer *renderer, int w, int h, float radius) {
    SDL_Surface *surface = SDL_CreateSurface(w, h, SDL_PIXELFORMAT_RGBA32);
    if (!surface) return NULL;
    for (int y = 0; y < h; ++y) {
        uint8_t *row = (uint8_t *) surface->pixels + y * surface->pitch;
        for (int x = 0; x < w; ++x) {
            float dx = MAX(fabsf(x + .5f - w * .5f) - (w * .5f - radius), 0.f);
            float dy = MAX(fabsf(y + .5f - h * .5f) - (h * .5f - radius), 0.f);
            float a = clampf(radius + .5f - sqrtf(dx * dx + dy * dy), 0, 1);
            row[4*x] = row[4*x+1] = row[4*x+2] = 255;
            row[4*x+3] = (uint8_t) (a * 255);
        }
    }
    SDL_Texture *tex = SDL_CreateTextureFromSurface(renderer, surface);
    SDL_DestroySurface(surface);
    if (tex) {
        SDL_SetTextureBlendMode(tex, SDL_BLENDMODE_BLEND);
        SDL_SetTextureScaleMode(tex, SDL_SCALEMODE_LINEAR);
    }
    return tex;
}

static void
stamp(SDL_Renderer *renderer, SDL_Texture *mask, float x, float y,
      float w, float h, unsigned rgb, uint8_t opacity) {
    if (!mask || w <= 0 || h <= 0) return;
    SDL_FRect rect = {x - w * .5f, y - h * .5f, w, h};
    SDL_SetTextureColorMod(mask, rgb >> 16, rgb >> 8, rgb);
    SDL_SetTextureAlphaMod(mask, opacity);
    SDL_RenderTexture(renderer, mask, NULL, &rect);
}

static void
draw_remove(struct sc_keymap *km, SDL_Renderer *r, SDL_FRect rect,
            float mx, float my, float scale) {
    float x = rect.x + rect.w * .5f, y = rect.y + rect.h * .5f;
    if (km->rebind_target != SC_KEYMAP_REBIND_NONE) return;
    bool hot = pt_in_rect(mx, my, rect);
    stamp(r, km->disc, x, y, rect.w+2, rect.h+2, 0x0C1529, 230);
    stamp(r, km->disc, x, y, rect.w, rect.h, hot ? 0xF04464 : 0x5C3B5B, 255);
    draw_ui_text(km, r, km->font_md, x, y - scale, "×", 255,255,255,255,1.f);
}

static void
draw_cap(struct sc_keymap *km, SDL_Renderer *r, float x, float y, float w,
         float h, unsigned tint, bool pressed, bool hover, float scale) {
    SDL_Texture *mask = w > h * 1.35f ? km->wide_keycap : km->keycap;
    bool bright = pressed || hover;
    float border = (bright ? 4 : 2.6f) * scale;
    stamp(r, mask, x, y + 2*scale, w + 3*scale, h + 4*scale, 0x02061C, 105);
    if (bright) stamp(r, mask, x, y, w + 6*scale, h + 6*scale, tint, 65);
    stamp(r, mask, x, y, w, h, tint, bright ? 255 : km->edit_mode ? 225 : 135);
    stamp(r, mask, x, y, w-border, h-border, pressed ? 0x186C71 : 0x10162E,
          km->edit_mode || bright ? 241 : 194);
    stamp(r, mask, x, y-scale, w-border, h-border-2*scale, tint, bright ? 45 : 16);
}

#include "keymap_draw.inc"

static void
draw_keymap_widgets(struct sc_keymap *km, const struct sc_screen *screen,
             SDL_Renderer *r, float s, float text_scale, float reveal) {
    if (!km->disc) {
        km->disc = make_mask(r, 192, 192, 96);
        km->keycap = make_mask(r, 60, 60, 18);
        km->wide_keycap = make_mask(r, 90, 60, 18);
    }
    float mx, my;
    SDL_GetMouseState(&mx, &my);
    mx *= s;
    my *= s;
    const unsigned ice = 0x9FCBFF, mint = 0x53F3D4, amber = 0xFFCC61;
    const unsigned warn = 0xFF748C, lilac = 0xB5A3FF;
    if (km->camera.enabled) {
        float x,y;
        frame_norm_to_renderer(screen,km->camera.nx,km->camera.ny,&x,&y);
        stamp(r,km->disc,x,y,76*s,76*s,km->camera.held ? mint : lilac,255);
        stamp(r,km->disc,x,y,73*s,73*s,0x161830,235);
        draw_ui_text(km,r,km->font_md,x,y,"Nhìn",255,255,255,255,text_scale);
        draw_ui_text(km,r,km->font_lg,x-26*s,y,"←",196,184,255,255,text_scale);
        draw_ui_text(km,r,km->font_lg,x+26*s,y,"→",196,184,255,255,text_scale);
        draw_ui_text(km,r,km->font_lg,x,y-22*s,"↑",196,184,255,255,text_scale);
        draw_ui_text(km,r,km->font_lg,x,y+22*s,"↓",196,184,255,255,text_scale);
        if (km->edit_mode) draw_remove(km,r,get_close_badge_rect(x,y,38*s,s),mx,my,s);
    }
    if (km->joy.enabled) {
        float x, y;
        frame_norm_to_renderer(screen, km->joy.nx, km->joy.ny, &x, &y);
        float radius = joystick_pixel_radius(km, screen);
        float d = radius * 2 * reveal;
        stamp(r, km->disc, x, y, d + 4*s, d + 4*s, 0x030A22, 74);
        stamp(r, km->disc, x, y, d, d, km->joy.active ? mint : ice, km->edit_mode ? 165 : 92);
        stamp(r, km->disc, x, y, d-3*s, d-3*s, 0x0B142E, 218);
        float knob = radius * .50f * reveal;
        stamp(r, km->disc, x, y, knob+4*s, knob+4*s, 0x020922, 160);
        float tx = x, ty = y;
        if (km->joy.active && !km->edit_mode) {
            frame_norm_to_renderer(screen, km->joy.cur_nx, km->joy.cur_ny, &tx, &ty);
            tx = x + (tx-x)*.43f;
            ty = y + (ty-y)*.43f;
        }
        stamp(r, km->disc, tx, ty, knob, knob, km->joy.active ? mint : ice, 210);
        stamp(r, km->disc, tx, ty, knob-3*s, knob-3*s, 0x233453, 255);
        stamp(r, km->disc, tx, ty, knob*.33f, knob*.33f, mint, 228);
        const SDL_Keycode keys[] = {km->joy.key_up,km->joy.key_left,km->joy.key_down,km->joy.key_right};
        const bool held[] = {km->joy.up_held,km->joy.left_held,km->joy.down_held,km->joy.right_held};
        const int dx[] = {0,-1,0,1}, dy[] = {-1,0,1,0};
        float side = MIN(32*s, radius * .62f);
        for (int i = 0; i < 4; ++i) {
            float kx = x + dx[i] * radius * .65f, ky = y + dy[i] * radius * .65f;
            bool pending = km->rebind_target == SC_KEYMAP_REBIND_DIRECTION && km->rebind_index == i;
            unsigned color = pending ? amber : held[i] ? mint : count_key_occurrences(km, keys[i]) > 1 ? warn : ice;
            if (side >= 17*s) draw_cap(km, r, kx, ky, side*reveal, side*reveal, color, held[i], false, s);
            char label[8];
            format_key_label(keys[i], label, sizeof(label));
            if (pending) strcpy(label, "?");
            if (radius > 17*s) draw_ui_text(km, r, side < 25*s ? km->font_sm : km->font_md,
                kx, ky, label, 255,255,255,245,text_scale);
        }
        if (km->edit_mode) {
            draw_remove(km, r, get_close_badge_rect(x,y,radius,s), mx,my,s);
            SDL_FRect handle = get_joy_resize_handle_rect(x,y,radius,s);
            float hx = handle.x + handle.w/2, hy = handle.y + handle.h/2;
            stamp(r, km->disc,hx,hy,20*s,20*s,0x10162E,250);
            stamp(r, km->disc,hx,hy,17*s,17*s,ice,255);
            SDL_SetRenderDrawColor(r,15,24,55,255);
            SDL_RenderLine(r,hx-3*s,hy-3*s,hx+3*s,hy+3*s);
            SDL_RenderLine(r,hx-s,hy+3*s,hx+3*s,hy+3*s);
            SDL_RenderLine(r,hx+3*s,hy-s,hx+3*s,hy+3*s);
        }
    }

    if (km->aim.enabled) {
        float x, y;
        frame_norm_to_renderer(screen, km->aim.nx, km->aim.ny, &x, &y);
        float radius = SC_KEYMAP_BTN_RADIUS_PX * 1.25f * s;
        bool pending = km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY;
        unsigned color = pending ? amber : km->aim.look_active ? mint :
            count_key_occurrences(km,km->aim.toggle_key)>1 ? warn : lilac;
        float d = 2*radius*reveal;
        stamp(r,km->disc,x,y,d+4*s,d+4*s,0x05081A,130);
        stamp(r,km->disc,x,y,d,d,color,230);
        stamp(r,km->disc,x,y,d-3*s,d-3*s,0x161830,241);
        // Reticle above the label so the crosshair never cuts through text.
        float cy = y - 8*s;
        stamp(r,km->disc,x,cy,14*s,14*s,color,255);
        stamp(r,km->disc,x,cy,11*s,11*s,0x161830,255);
        stamp(r,km->disc,x,cy,4*s,4*s,color,255);
        for (int i = -1; i <= 1; i+=2) {
            stamp(r,km->wide_keycap,x+8*i*s,cy,5*s,2*s,color,255);
            stamp(r,km->keycap,x,cy+8*i*s,2*s,5*s,color,255);
        }
        char label[8];
        format_key_label(km->aim.toggle_key,label,sizeof(label));
        if (km->aim.toggle_key == SDLK_LALT) strcpy(label, "Alt L");
        if (km->aim.toggle_key == SDLK_RALT) strcpy(label, "Alt R");
        draw_ui_text(km,r,km->font_sm,x,y+10*s,pending ? "KEY?" : label,
                     255,255,255,255,text_scale);
        if (km->edit_mode) draw_remove(km,r,get_close_badge_rect(x,y,radius,s),mx,my,s);
    }

    struct key_label labels[SC_KEYMAP_MAX_BUTTONS];
    layout_keys(km, screen, s, labels);
    for (size_t i = 0; i < km->button_count; ++i) {
        const struct key_label *p = &labels[i];
        const struct sc_keymap_button *b = &km->buttons[i];
        if (b->action == SC_MAP_SWIPE && km->edit_mode)
            draw_trace(km,screen,r,b,s,km->timing_index == (int)i || km->rebind_index == (int)i);
        if (fabsf(p->anchor_x - p->x) > s || fabsf(p->anchor_y - p->y) > s) {
            SDL_SetRenderDrawColor(r,180,214,255,205);
            SDL_RenderLine(r,p->anchor_x,p->anchor_y,p->x,p->y);
            stamp(r,km->disc,p->anchor_x,p->anchor_y,6*s,6*s,ice,240);
        }
    }
    for (size_t i = 0; i < km->button_count; ++i) {
        const struct sc_keymap_button *b = &km->buttons[i];
        const struct key_label *p = &labels[i];
        bool pending = km->rebind_target == SC_KEYMAP_REBIND_BUTTON && km->rebind_index == (int)i;
        bool hover = km->edit_mode && fabsf(mx-p->x)<=p->half_width && fabsf(my-p->y)<=18*s;
        bool mouse = b->key == SC_KEYMAP_MOUSE_LEFT || b->key == SC_KEYMAP_MOUSE_RIGHT;
        bool duplicate = count_key_occurrences(km,b->key)>1;
        bool selected = km->edit_mode && km->timing_index == (int)i;
        unsigned color = pending ? amber : duplicate ? warn : b->pressed || selected ? mint
                         : b->action ? lilac : is_mouse(b->key) ? mint : ice;
        if (selected && !pending) {
            stamp(r,km->keycap,p->x,p->y,2*p->half_width+8*s,44*s,mint,80);
        }
        draw_cap(km,r,p->x,p->y,2*p->half_width*reveal,36*s*reveal,color,b->pressed,hover || pending,s);
        if (b->action && !pending) {
            static const char *const tags[] = {"", "x2", "REP", "", "LOCK", "SWIPE", "UP", "TAP", "MAC", "SCR"};
            char duration[12];
            const char *tag = tags[b->action];
            if (b->action == SC_MAP_LONG || (km->edit_mode && b->action == SC_MAP_SWIPE)) {
                snprintf(duration, sizeof(duration), "%ums", button_ms(b));
                tag = duration;
            }
            if (b->action == SC_MAP_BURST) {
                snprintf(duration,sizeof(duration),"x%u",b->taps);
                tag = duration;
            }
            char label[8];
            format_key_label(b->key, label, sizeof(label));
            draw_ui_text(km,r,km->font_sm,p->x,p->y-7*s,label,255,255,255,255,text_scale);
            draw_ui_text(km,r,km->font_sm,p->x,p->y+7*s,tag,202,191,255,255,text_scale*.85f);
        } else if (mouse && !pending) {
            // Mouse glyph with its bound half illuminated.
            float x = p->x - 9*s, y = p->y;
            stamp(r,km->disc,x,y,15*s,22*s,mint,240);
            stamp(r,km->disc,x,y,12*s,19*s,0x15253C,255);
            bool left = b->key == SC_KEYMAP_MOUSE_LEFT;
            stamp(r,km->keycap,x+(left ? -3 : 3)*s,y-3*s,5*s,8*s,mint,255);
            draw_ui_text(km,r,km->font_md,p->x+10*s,y,left ? "L" : "R",231,255,250,255,text_scale);
        } else {
            char label[8];
            format_key_label(b->key,label,sizeof(label));
            if (b->key == SDLK_SPACE) strcpy(label,"Space");
            if (b->key == SDLK_LSHIFT) strcpy(label,"Shift L");
            if (b->key == SDLK_RSHIFT) strcpy(label,"Shift R");
            if (pending) strcpy(label,"KEY?");
            TTF_Font *font = strlen(label)>3 ? km->font_sm : km->font_lg;
            draw_ui_text(km,r,font,p->x,p->y,label,255,pending ? 215 : 255,
                         pending ? 113 : 255,255,text_scale);
        }
        if (km->edit_mode && km->rebind_target == SC_KEYMAP_REBIND_NONE) {
            SDL_FRect badge = label_close_rect(p,s);
            if (selected || hover || pt_in_rect(mx,my,badge)) draw_remove(km,r,badge,mx,my,s);
        }
    }
    if (km->edit_mode) {
        if (km->drag_target == SC_KEYMAP_DRAG_RECORD && km->drag_moved)
            draw_trace(km,screen,r,&km->recording,s,true);
        draw_editor(km,screen,r,s,text_scale,mx,my);
    }
}

// Send changes only. Hex-encoded UTF-8 keeps profile names on a single line.
static void
publish_game_state(struct sc_keymap *km, const struct sc_screen *screen) {
    unsigned flags = km->active | (km->edit_mode << 1) | (km->show_overlay << 2)
        | ((screen->render_fit == SC_RENDER_FIT_STRETCHED) << 3)
        | (km->joy.enabled << 4) | (km->aim.enabled << 5)
        | ((count_key_occurrences(km, SC_KEYMAP_MOUSE_LEFT) > 0) << 6)
        | ((count_key_occurrences(km, SC_KEYMAP_MOUSE_RIGHT) > 0) << 7)
        | (km->aim.look_active << 8)
        | ((km->rebind_target != SC_KEYMAP_REBIND_NONE) << 9)
        | (km->rebind_is_new << 23)
        | ((km->confirm_discard && host_discard(km)) << 16)
        | (km->save_failed << 17) | (km->suspended << 18)
        | (km->app_saved << 19) | (km->load_error << 20)
        | ((km->edit_mode && km->draft_active) << 21);
    if ((km->aim.enabled && count_key_occurrences(km, km->aim.toggle_key) > 1) ||
            (km->joy.enabled && (count_key_occurrences(km, km->joy.key_up) > 1 ||
                                 count_key_occurrences(km, km->joy.key_left) > 1 ||
                                 count_key_occurrences(km, km->joy.key_down) > 1 ||
                                 count_key_occurrences(km, km->joy.key_right) > 1))) {
        flags |= 1u << 10;
    }
    for (size_t i = 0; i < km->button_count; ++i) {
        if (km->buttons[i].direct_mouse) flags |= 1u << 22;
    }
    if (km->camera.enabled) {
        for (SDL_Keycode key = SDLK_RIGHT; key <= SDLK_UP; ++key)
            if (count_key_occurrences(km,key) > 1) flags |= 1u << 10;
    }
    if (km->active && !km->edit_mode) {
        for (unsigned i = 0; i < 5; ++i) {
            if (count_key_occurrences(km, SDLK_F7 + i)) flags |= 1u << (11 + i);
        }
    }
    char state[sizeof(km->last_sidebar_state)];
    char aim[8];
    format_key_label(km->aim.toggle_key, aim, sizeof(aim));
    int n = snprintf(state, sizeof(state), "MIRRA_GAME %u %u %d %d %u", flags,
                     (unsigned) km->current_profile, (int) lroundf(km->joy.radius * 1000),
                     (int) lroundf(km->aim.sensitivity * 10), (unsigned) km->button_count);
    static const char digits[] = "0123456789ABCDEF";
    for (size_t i = 0; i <= km->profile_count; ++i) {
        const char *s = i ? km->profiles[i - 1].name : aim;
        state[n++] = ' ';
        while (*s && (size_t) n + 2 < sizeof(state)) {
            unsigned char c = (unsigned char) *s++;
            state[n++] = digits[c >> 4];
            state[n++] = digits[c & 15];
        }
    }
    if (km->per_app) {
        n += snprintf(state+n, sizeof(state)-n, " !%s", km->package);
    }
    if (km->sequence_open) {
        n += sequence_state(km,screen,state+n,sizeof(state)-n);
    }
    // A single snapshot ties the selected point and the list to the same token.
    // Indices distinguish points that share a key, including two identical swipes.
    if (km->edit_mode && km->point_list && !km->sequence_open) {
        n += snprintf(state+n, sizeof(state)-n, " #%u:%d",
                      (unsigned)km->timing_token, km->timing_index);
        for (size_t i = 0; i < km->button_count; ++i) {
            const struct sc_keymap_button *b = &km->buttons[i];
            if (!b->key) continue;
            if ((size_t)n + 30 >= sizeof(state)) return;
            char label[8];
            format_key_label(b->key, label, sizeof(label));
            n += snprintf(state+n, sizeof(state)-n, ",%u:%u:%u:%d:",
                          (unsigned)i, (unsigned)b->action, button_ms(b),
                          count_key_occurrences(km,b->key) > 1);
            for (const char *p = label; *p; ++p) {
                state[n++] = digits[(unsigned char)*p >> 4];
                state[n++] = digits[*p & 15];
            }
        }
    }
    state[n] = '\0';
    if (strcmp(km->last_sidebar_state, state)) {
        memcpy(km->last_sidebar_state, state, n + 1);
        puts(state);
        fflush(stdout);
    }
}

void
sc_keymap_render(struct sc_keymap *km, const struct sc_screen *screen,
                 SDL_Renderer *renderer) {
    if (!screen->rect.w || !screen->rect.h || !screen->video) {
        return;
    }

    // Animate the keycap artwork only. Key positions, hit tests and touch
    // coordinates are always computed from the final layout.
    uint8_t mode = km->suspended ? 0 : km->edit_mode ? 2 : (km->active && km->show_overlay);
    float reveal = 1.f;
    if (km->widget_motion && (km->widget_mode != mode || km->widget_until)) {
        uint64_t now = SDL_GetTicks();
        if (km->widget_mode != mode) {
            km->widget_mode = mode;
            km->widget_until = mode ? now + 160 : 0;
        }
        km->widget_redraw = 0;
        if (now < km->widget_until) {
            float t = (km->widget_until - now) / 160.f;
            reveal = 1.f - .12f * t * t * t;
            km->widget_redraw = MIN(now + 16, km->widget_until);
        } else {
            km->widget_until = 0;
        }
    }
    if (km->docked) {
        publish_game_state(km, screen);
        if (km->sequence_open) return;
        if (!mode && !km->confirm_discard) {
            return;
        }
    }
    float scale = sc_sdl_get_window_pixel_density(screen->window);
    float text_scale = MAX(1.0f, 1.15f * scale);
    ensure_ttf(km, renderer, scale);
    SDL_SetRenderDrawBlendMode(renderer, SDL_BLENDMODE_BLEND);

    if (mode) {
        draw_keymap_widgets(km, screen, renderer, scale, text_scale, reveal);
    }

    if (km->confirm_discard && !host_discard(km)) {
        draw_discard(km, renderer, discard_layout(screen, scale));
        return;
    }

    // 2. Edit Mode Floating Glass Card
    if (km->docked) {
        return;
    }
    if (km->edit_mode) {
        struct ui_panel_rects p = get_panel_rects(km, screen, scale);
        fill_rounded_rect(renderer, p.panel, 14.0f * scale, 15, 22, 36, 235);
        draw_rounded_rect(renderer, p.panel, 14.0f * scale, 56, 78, 110, 210);

        draw_ui_text(km, renderer, km->font_lg,
                     p.panel.x + p.panel.w * 0.44f, p.panel.y + 21.0f * scale,
                     "Keymap Studio", 241, 245, 249, 255, text_scale);

        // Flip panel side button (< / >)
        fill_rounded_rect(renderer, p.btn_flip, 6.0f * scale, 30, 41, 59, 230);
        draw_rounded_rect(renderer, p.btn_flip, 6.0f * scale, 71, 85, 105, 200);
        draw_ui_text(km, renderer, km->font_sm,
                     p.btn_flip.x + p.btn_flip.w * 0.5f,
                     p.btn_flip.y + p.btn_flip.h * 0.5f,
                     km->panel_on_left ? ">>" : "<<", 203, 213, 225, 255, text_scale * 0.8f);

        // Profile Dropdown + Inline Rename
        if (km->renaming_profile) {
            fill_rounded_rect(renderer, p.dropdown_btn, 7.0f * scale, 20, 35, 60, 245);
            draw_rounded_rect(renderer, p.dropdown_btn, 7.0f * scale, 56, 189, 248, 255);
            char rbuf[40];
            snprintf(rbuf, sizeof(rbuf), "%s|", km->rename_buf);
            draw_ui_text(km, renderer, km->font_sm,
                         p.dropdown_btn.x + p.dropdown_btn.w * 0.5f,
                         p.dropdown_btn.y + p.dropdown_btn.h * 0.5f,
                         rbuf, 255, 255, 255, 255, text_scale * 0.85f);

            fill_rounded_rect(renderer, p.btn_rename, 7.0f * scale, 16, 185, 129, 240);
            draw_ui_text(km, renderer, km->font_sm,
                         p.btn_rename.x + p.btn_rename.w * 0.5f,
                         p.btn_rename.y + p.btn_rename.h * 0.5f,
                         "OK", 255, 255, 255, 255, text_scale * 0.8f);
        } else {
            fill_rounded_rect(renderer, p.dropdown_btn, 7.0f * scale, 26, 36, 56, 240);
            draw_rounded_rect(renderer, p.dropdown_btn, 7.0f * scale, 56, 189, 248, 190);
            char prof_lbl[40];
            snprintf(prof_lbl, sizeof(prof_lbl), "%.16s  v",
                     km->profiles[km->current_profile].name);
            draw_ui_text(km, renderer, km->font_sm,
                         p.dropdown_btn.x + p.dropdown_btn.w * 0.5f,
                         p.dropdown_btn.y + p.dropdown_btn.h * 0.5f,
                         prof_lbl, 241, 245, 249, 255, text_scale * 0.85f);

            fill_rounded_rect(renderer, p.btn_rename, 7.0f * scale, 30, 41, 59, 235);
            draw_rounded_rect(renderer, p.btn_rename, 7.0f * scale, 71, 85, 105, 200);
            draw_ui_text(km, renderer, km->font_sm,
                         p.btn_rename.x + p.btn_rename.w * 0.5f,
                         p.btn_rename.y + p.btn_rename.h * 0.5f,
                         "Ed", 203, 213, 225, 255, text_scale * 0.8f);
        }

        draw_panel_tool(km, renderer, p.tool_click, "+", "Add Key", true, scale, text_scale);
        draw_panel_tool(km, renderer, p.tool_wasd, "W", "WASD Stick", km->joy.enabled, scale, text_scale);
        draw_panel_tool(km, renderer, p.tool_view, "O", "Mouse Aim", km->aim.enabled, scale, text_scale);

        // WASD Size Stepper
        fill_rounded_rect(renderer, p.btn_joy_dec, 6.0f * scale, 30, 41, 59, 235);
        fill_rounded_rect(renderer, p.btn_joy_inc, 6.0f * scale, 30, 41, 59, 235);
        draw_rounded_rect(renderer, p.btn_joy_dec, 6.0f * scale, 71, 85, 105, 200);
        draw_rounded_rect(renderer, p.btn_joy_inc, 6.0f * scale, 71, 85, 105, 200);
        draw_ui_text(km, renderer, km->font_md,
                     p.btn_joy_dec.x + p.btn_joy_dec.w * 0.5f,
                     p.btn_joy_dec.y + p.btn_joy_dec.h * 0.5f, "-", 255, 255, 255, 255, text_scale);
        draw_ui_text(km, renderer, km->font_md,
                     p.btn_joy_inc.x + p.btn_joy_inc.w * 0.5f,
                     p.btn_joy_inc.y + p.btn_joy_inc.h * 0.5f, "+", 255, 255, 255, 255, text_scale);
        char jsz_buf[24];
        snprintf(jsz_buf, sizeof(jsz_buf), "WASD: %.0f%%", km->joy.radius * 100.0f);
        draw_ui_text(km, renderer, km->font_sm, p.panel.x + p.panel.w * 0.5f,
                     p.btn_joy_dec.y + p.btn_joy_dec.h * 0.5f,
                     jsz_buf, 226, 232, 240, 255, text_scale * 0.85f);

        // Aim Toggle Key
        if (km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY) {
            fill_rounded_rect(renderer, p.btn_aim_key, 7.0f * scale, 120, 75, 15, 240);
            draw_rounded_rect(renderer, p.btn_aim_key, 7.0f * scale, 245, 158, 11, 255);
        } else {
            fill_rounded_rect(renderer, p.btn_aim_key, 7.0f * scale, 26, 36, 56, 235);
            draw_rounded_rect(renderer, p.btn_aim_key, 7.0f * scale, 56, 189, 248, 180);
        }
        char aim_buf[32];
        if (km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY) {
            snprintf(aim_buf, sizeof(aim_buf), "Press Aim Key...");
        } else {
            char klbl[8];
            format_key_label(km->aim.toggle_key, klbl, sizeof(klbl));
            snprintf(aim_buf, sizeof(aim_buf), "Aim Key: [ %s ]", klbl);
        }
        draw_ui_text(km, renderer, km->font_sm,
                     p.btn_aim_key.x + p.btn_aim_key.w * 0.5f,
                     p.btn_aim_key.y + p.btn_aim_key.h * 0.5f,
                     aim_buf, 241, 245, 249, 255, text_scale * 0.85f);

        // Sensitivity Stepper
        fill_rounded_rect(renderer, p.btn_sens_dec, 6.0f * scale, 30, 41, 59, 235);
        fill_rounded_rect(renderer, p.btn_sens_inc, 6.0f * scale, 30, 41, 59, 235);
        draw_rounded_rect(renderer, p.btn_sens_dec, 6.0f * scale, 71, 85, 105, 200);
        draw_rounded_rect(renderer, p.btn_sens_inc, 6.0f * scale, 71, 85, 105, 200);
        draw_ui_text(km, renderer, km->font_md,
                     p.btn_sens_dec.x + p.btn_sens_dec.w * 0.5f,
                     p.btn_sens_dec.y + p.btn_sens_dec.h * 0.5f, "-", 255, 255, 255, 255, text_scale);
        draw_ui_text(km, renderer, km->font_md,
                     p.btn_sens_inc.x + p.btn_sens_inc.w * 0.5f,
                     p.btn_sens_inc.y + p.btn_sens_inc.h * 0.5f, "+", 255, 255, 255, 255, text_scale);
        char sens_buf[24];
        snprintf(sens_buf, sizeof(sens_buf), "Sens: %.1f", km->aim.sensitivity);
        draw_ui_text(km, renderer, km->font_sm, p.panel.x + p.panel.w * 0.5f,
                     p.btn_sens_dec.y + p.btn_sens_dec.h * 0.5f,
                     sens_buf, 226, 232, 240, 255, text_scale * 0.85f);

        // Toggle Switches
        draw_toggle_switch(km, renderer, p.chk_hints, "Show Hints", km->show_overlay, scale, text_scale);
        draw_toggle_switch(km, renderer, p.chk_active, "Enable Keymap", km->active, scale, text_scale);

        // Reset & Save
        fill_rounded_rect(renderer, p.btn_restore, 8.0f * scale, 45, 55, 72, 235);
        draw_rounded_rect(renderer, p.btn_restore, 8.0f * scale, 90, 105, 128, 200);
        draw_ui_text(km, renderer, km->font_sm,
                     p.btn_restore.x + p.btn_restore.w * 0.5f,
                     p.btn_restore.y + p.btn_restore.h * 0.5f,
                     "Reset", 226, 232, 240, 255, text_scale * 0.88f);

        fill_rounded_rect(renderer, p.btn_save, 8.0f * scale, 14, 165, 233, 250);
        draw_rounded_rect(renderer, p.btn_save, 8.0f * scale, 56, 189, 248, 255);
        draw_ui_text(km, renderer, km->font_sm,
                     p.btn_save.x + p.btn_save.w * 0.5f,
                     p.btn_save.y + p.btn_save.h * 0.5f,
                     "Save", 255, 255, 255, 255, text_scale * 0.9f);

        // Open Profile Dropdown List
        if (km->dropdown_open) {
            float lw = p.dropdown_btn.w + p.btn_rename.w + 6.0f * scale;
            float ly = p.dropdown_btn.y + p.dropdown_btn.h + 4.0f * scale;
            size_t total_rows = km->profile_count
                + (km->profile_count < SC_KEYMAP_MAX_PROFILES ? 1 : 0);
            SDL_FRect bg_list = { p.dropdown_btn.x, ly, lw, p.dropdown_item_h * (float) total_rows };
            fill_rounded_rect(renderer, bg_list, 8.0f * scale, 18, 26, 44, 248);

            for (size_t i = 0; i < km->profile_count; ++i) {
                SDL_FRect ir = { p.dropdown_btn.x, ly + p.dropdown_item_h * (float) i, lw, p.dropdown_item_h };
                if (i == km->current_profile) {
                    fill_rounded_rect(renderer, ir, 6.0f * scale, 14, 130, 195, 230);
                }
                draw_ui_text(km, renderer, km->font_sm,
                             ir.x + ir.w * 0.44f, ir.y + ir.h * 0.5f,
                             km->profiles[i].name, 241, 245, 249, 255, text_scale * 0.85f);
                if (km->profile_count > 1) {
                    draw_ui_text(km, renderer, km->font_sm,
                                 ir.x + lw - 13.0f * scale, ir.y + ir.h * 0.5f,
                                 "x", 248, 113, 113, 230, text_scale * 0.8f);
                }
            }
            if (km->profile_count < SC_KEYMAP_MAX_PROFILES) {
                SDL_FRect add_r = { p.dropdown_btn.x, ly + p.dropdown_item_h * (float) km->profile_count, lw, p.dropdown_item_h };
                draw_ui_text(km, renderer, km->font_sm,
                             add_r.x + add_r.w * 0.5f, add_r.y + add_r.h * 0.5f,
                             "+ New Game", 56, 189, 248, 255, text_scale * 0.85f);
            }
            draw_rounded_rect(renderer, bg_list, 8.0f * scale, 56, 189, 248, 210);
        }
        return;
    }

    // 3. Top-Right Floating Glass Pill Toolbar
    struct ui_toolbar_rects tb = get_toolbar_rects(km, screen, scale);
    fill_rounded_rect(renderer, tb.bar, 11.0f * scale, 15, 22, 36, km->toolbar_collapsed ? 170 : 205);
    draw_rounded_rect(renderer, tb.bar, 11.0f * scale, 60, 82, 115, 190);

    // Collapse/Expand button (>> / <<)
    fill_rounded_rect(renderer, tb.btn_collapse, 7.0f * scale, 30, 41, 59, 220);
    draw_rounded_rect(renderer, tb.btn_collapse, 7.0f * scale, 71, 85, 105, 190);
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_collapse.x + tb.btn_collapse.w * 0.5f,
                 tb.btn_collapse.y + tb.btn_collapse.h * 0.5f,
                 km->toolbar_collapsed ? "<<" : ">>", 203, 213, 225, 255, text_scale * 0.8f);

    if (!km->toolbar_collapsed) {
        // Profile selector
    fill_rounded_rect(renderer, tb.btn_profile, 7.0f * scale, 28, 39, 60, 225);
    draw_rounded_rect(renderer, tb.btn_profile, 7.0f * scale, 56, 189, 248, 175);
    char tb_prof[24];
    snprintf(tb_prof, sizeof(tb_prof), "%.10s v",
             km->profiles[km->current_profile].name);
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_profile.x + tb.btn_profile.w * 0.5f,
                 tb.btn_profile.y + tb.btn_profile.h * 0.5f,
                 tb_prof, 241, 245, 249, 255, text_scale * 0.8f);

    // Edit ("Set")
    fill_rounded_rect(renderer, tb.btn_edit, 7.0f * scale, 30, 44, 68, 225);
    draw_rounded_rect(renderer, tb.btn_edit, 7.0f * scale, 56, 189, 248, 190);
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_edit.x + tb.btn_edit.w * 0.5f,
                 tb.btn_edit.y + tb.btn_edit.h * 0.5f,
                 "Set", 241, 245, 249, 255, text_scale * 0.82f);

    // Keymap ON/OFF
    if (km->active) {
        fill_rounded_rect(renderer, tb.btn_toggle, 7.0f * scale, 16, 185, 129, 235);
    } else {
        fill_rounded_rect(renderer, tb.btn_toggle, 7.0f * scale, 51, 65, 85, 220);
    }
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_toggle.x + tb.btn_toggle.w * 0.5f,
                 tb.btn_toggle.y + tb.btn_toggle.h * 0.5f,
                 km->active ? "ON" : "OFF", 255, 255, 255, 255, text_scale * 0.82f);

    // Hints
    if (km->show_overlay) {
        fill_rounded_rect(renderer, tb.btn_hints, 7.0f * scale, 28, 60, 92, 225);
        draw_rounded_rect(renderer, tb.btn_hints, 7.0f * scale, 56, 189, 248, 175);
    } else {
        fill_rounded_rect(renderer, tb.btn_hints, 7.0f * scale, 40, 48, 64, 210);
    }
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_hints.x + tb.btn_hints.w * 0.5f,
                 tb.btn_hints.y + tb.btn_hints.h * 0.5f,
                 km->show_overlay ? "Eye" : "Off", 226, 232, 240, 245, text_scale * 0.8f);

    // Fill 16:9 / Fit toggle
    bool is_stretched = screen->render_fit == SC_RENDER_FIT_STRETCHED;
    if (is_stretched) {
        fill_rounded_rect(renderer, tb.btn_fill, 7.0f * scale, 14, 165, 233, 230);
    } else {
        fill_rounded_rect(renderer, tb.btn_fill, 7.0f * scale, 30, 44, 68, 220);
    }
    draw_ui_text(km, renderer, km->font_sm,
                 tb.btn_fill.x + tb.btn_fill.w * 0.5f,
                 tb.btn_fill.y + tb.btn_fill.h * 0.5f,
                 is_stretched ? "Fit" : "Fill", 241, 245, 249, 255, text_scale * 0.8f);

    // Quick Profile Dropdown
    if (km->toolbar_dropdown_open) {
        float lw = tb.btn_profile.w + 36.0f * scale;
        float ly = tb.bar.y + tb.bar.h + 4.0f * scale;
        SDL_FRect bg_list = { tb.btn_profile.x, ly, lw, tb.item_h * (float) km->profile_count };
        fill_rounded_rect(renderer, bg_list, 8.0f * scale, 18, 26, 44, 245);
        for (size_t i = 0; i < km->profile_count; ++i) {
            SDL_FRect ir = { tb.btn_profile.x, ly + tb.item_h * (float) i, lw, tb.item_h };
            if (i == km->current_profile) {
                fill_rounded_rect(renderer, ir, 6.0f * scale, 14, 130, 195, 230);
            }
            draw_ui_text(km, renderer, km->font_sm,
                         ir.x + ir.w * 0.5f, ir.y + ir.h * 0.5f,
                         km->profiles[i].name, 241, 245, 249, 255, text_scale * 0.85f);
        }
        draw_rounded_rect(renderer, bg_list, 8.0f * scale, 56, 189, 248, 210);
    }
    } // end if (!km->toolbar_collapsed)

    // Mouse Look active pill
    if (km->active && km->aim.look_active) {
        SDL_FRect mbadge = {
            .x = tb.bar.x - 134.0f * scale,
            .y = tb.bar.y + 4.0f * scale,
            .w = 124.0f * scale,
            .h = 30.0f * scale,
        };
        fill_rounded_rect(renderer, mbadge, 9.0f * scale, 16, 185, 129, 225);
        draw_rounded_rect(renderer, mbadge, 9.0f * scale, 52, 211, 153, 245);
        char klbl[8];
        format_key_label(km->aim.toggle_key, klbl, sizeof(klbl));
        char mbuf[28];
        snprintf(mbuf, sizeof(mbuf), "Mouse ON (%s)", klbl);
        draw_ui_text(km, renderer, km->font_sm,
                     mbadge.x + mbadge.w * 0.5f, mbadge.y + mbadge.h * 0.5f,
                     mbuf, 255, 255, 255, 255, text_scale * 0.82f);
    }
}

static void
save_gesture(FILE *f, const struct sc_keymap_button *b) {
    if (b->direct_mouse) fprintf(f, "direct_mouse=1\n");
    if (!b->action && !b->timing_ms) return;
    fprintf(f, "gesture=%u,%.4f,%.4f,%u\n", (unsigned)b->action,
            b->end_x, b->end_y, button_ms(b));
    if (is_sequence(b)) {
        save_sequence(f,&b->sequence);
        return;
    }
    if (b->action == SC_MAP_BURST) fprintf(f,"taps=%u\n",b->taps);
    for (unsigned i = 0; i < b->sample_count; ++i) {
        const struct sc_keymap_sample *pt = &b->samples[i];
        fprintf(f, "sample=%u,%u,%u\n", pt->ms, pt->x, pt->y);
    }
}

bool
sc_keymap_save(struct sc_keymap *km) {
    // Profile switches, renames and deletions only affect the draft until F10.
    if (km->edit_mode) return true;
    if (!km->config_path) {
        return false;
    }
    sync_working_to_profile(km);

    // Keep the previous layout intact until the complete draft is on disk.
    char *temp;
    if (SDL_asprintf(&temp, "%s.%llu.tmp", km->config_path,
                     (unsigned long long) SDL_GetTicksNS()) < 0) return false;
    FILE *f = fopen(temp, "wx");
    if (!f) {
        SDL_free(temp);
        return false;
    }
    fprintf(f, "# scrcpy keymap configuration\n");
    fprintf(f, "active_profile=%s\n", km->profiles[km->current_profile].name);
    if (km->per_app) fprintf(f, "active_id=%s\n", km->profiles[km->current_profile].id);
    for (size_t pi = 0; pi < km->profile_count; ++pi) {
        const struct sc_keymap_profile *p = &km->profiles[pi];
        fprintf(f, "\n[profile:%s]\n", p->name);
        if (km->per_app) fprintf(f, "id=%s\n", p->id);
        fprintf(f, "joystick=%d,%.4f,%.4f,%.4f,%u,%u,%u,%u\n",
                p->joy.enabled ? 1 : 0,
                p->joy.nx, p->joy.ny, p->joy.radius,
                (unsigned) p->joy.key_up, (unsigned) p->joy.key_down,
                (unsigned) p->joy.key_left, (unsigned) p->joy.key_right);
        fprintf(f, "aim=%d,%.4f,%.4f,%.4f,%u\n",
                p->aim.enabled ? 1 : 0,
                p->aim.nx, p->aim.ny, p->aim.sensitivity,
                (unsigned) p->aim.toggle_key);
        fprintf(f, "aim_y=%.4f\n", p->aim.sensitivity_y);
        fprintf(f, "camera=%d,%.4f,%.4f,%.4f\n", p->camera.enabled,
                p->camera.nx, p->camera.ny, p->camera.speed);
        // Keep the existing ini format, including the disabled state.
        for (int side = 0; side < 2; ++side) {
            SDL_Keycode mouse = side ? SC_KEYMAP_MOUSE_RIGHT : SC_KEYMAP_MOUSE_LEFT;
            const struct sc_keymap_button *binding = NULL;
            for (size_t i = 0; i < p->button_count; ++i) {
                if (p->buttons[i].key == mouse) binding = &p->buttons[i];
            }
            fprintf(f, "%s=%d,%.4f,%.4f\n", side ? "rmb" : "lmb", binding != NULL,
                    binding ? binding->nx : 0.f, binding ? binding->ny : 0.f);
            if (binding) save_gesture(f, binding);
        }
        for (size_t i = 0; i < p->button_count; ++i) {
            if (p->buttons[i].key == SC_KEYMAP_MOUSE_LEFT ||
                    p->buttons[i].key == SC_KEYMAP_MOUSE_RIGHT ||
                    p->buttons[i].key == SDLK_UNKNOWN) continue;
            fprintf(f, "button=%u,%.4f,%.4f\n",
                    (unsigned) p->buttons[i].key,
                    p->buttons[i].nx, p->buttons[i].ny);
            save_gesture(f, &p->buttons[i]);
        }
    }
    bool ok = !ferror(f);
    if (fclose(f)) ok = false;
    if (ok) ok = SDL_RenamePath(temp, km->config_path);
    if (!ok) SDL_RemovePath(temp);
    SDL_free(temp);
    return ok;
}

bool
sc_keymap_load(struct sc_keymap *km) {
    if (!km->config_path) {
        return false;
    }
    FILE *f = fopen(km->config_path, "r");
    if (!f) {
        return false;
    }

    char active_name[SC_KEYMAP_PROFILE_NAME_LEN] = {0};
    char active_id[33] = {0};
    struct sc_keymap_profile *cur = NULL;
    size_t loaded_count = 0;
    bool has_sections = false;

    char line[256];
    while (fgets(line, sizeof(line), f)) {
        size_t len = strlen(line);
        while (len > 0 && (line[len - 1] == '\n' || line[len - 1] == '\r')) {
            line[--len] = '\0';
        }
        if (line[0] == '#' || line[0] == '\0') {
            continue;
        }
        if (!strncmp(line, "active_id=", 10) && len == 42) {
            memcpy(active_id, line + 10, 33);
            continue;
        }
        if (strncmp(line, "active_profile=", 15) == 0) {
            snprintf(active_name, sizeof(active_name), "%.31s", line + 15);
            continue;
        }
        if (strncmp(line, "[profile:", 9) == 0 && len > 10 && line[len - 1] == ']') {
            if (loaded_count < SC_KEYMAP_MAX_PROFILES) {
                has_sections = true;
                line[len - 1] = '\0';
                cur = &km->profiles[loaded_count++];
                profile_init_defaults(cur, line + 9, true);
                cur->button_count = 0;
            } else {
                cur = NULL;
            }
            continue;
        }

        if (!cur && !has_sections) {
            if (km->per_app) continue;
            loaded_count = 1;
            cur = &km->profiles[0];
            profile_init_defaults(cur, "Default", true);
            cur->button_count = 0;
        }
        if (!cur) {
            continue;
        }

        if (!strncmp(line, "id=", 3) && len == 35 && strspn(line + 3, "0123456789abcdef") == 32) {
            memcpy(cur->id, line + 3, 33);
            continue;
        }
        int enabled = 1;
        float nx = 0, ny = 0, val = 0;
        unsigned ku = 0, kd = 0, kl = 0, kr = 0;
        if (sscanf(line, "joystick=%d,%f,%f,%f,%u,%u,%u,%u",
                   &enabled, &nx, &ny, &val, &ku, &kd, &kl, &kr) == 8) {
            cur->joy.enabled = enabled != 0;
            cur->joy.nx = clampf(nx, 0.0f, 1.0f);
            cur->joy.ny = clampf(ny, 0.0f, 1.0f);
            cur->joy.radius = clampf(val, 0.05f, 0.38f);
            cur->joy.key_up = (SDL_Keycode) ku;
            cur->joy.key_down = (SDL_Keycode) kd;
            cur->joy.key_left = (SDL_Keycode) kl;
            cur->joy.key_right = (SDL_Keycode) kr;
            continue;
        }

        unsigned key = 0;
        if (sscanf(line, "aim=%d,%f,%f,%f,%u",
                   &enabled, &nx, &ny, &val, &key) == 5) {
            cur->aim.enabled = enabled != 0;
            cur->aim.nx = clampf(nx, 0.05f, 0.95f);
            cur->aim.ny = clampf(ny, 0.05f, 0.95f);
            cur->aim.sensitivity_y = cur->aim.sensitivity = clampf(val, 0.2f, 4.0f);
            cur->aim.toggle_key = (SDL_Keycode) key;
            continue;
        }

        if (sscanf(line, "aim_y=%f", &val) == 1 && isfinite(val)) {
            cur->aim.sensitivity_y = clampf(val, .2f, 4.f);
            continue;
        }
        if (sscanf(line, "camera=%d,%f,%f,%f", &enabled,&nx,&ny,&val)==4 &&
                isfinite(nx) && isfinite(ny) && isfinite(val)) {
            cur->camera.enabled = enabled != 0;
            cur->camera.nx = clampf(nx,.05f,.95f);
            cur->camera.ny = clampf(ny,.05f,.95f);
            cur->camera.speed = clampf(val,.2f,4.f);
            continue;
        }
        if (cur->button_count) {
            struct sc_keymap_button *b = &cur->buttons[cur->button_count-1];
            if (!strcmp(line,"direct_mouse=1") &&
                    (b->key == SC_KEYMAP_MOUSE_LEFT || b->key == SC_KEYMAP_MOUSE_RIGHT)) {
                b->direct_mouse = true;
                continue;
            }
            if (is_sequence(b) && !strncmp(line,"sequence=",9)) {
                if (!load_sequence(f,line,&b->sequence)) {
                    fclose(f);
                    return false;
                }
                continue;
            }
            unsigned t, x, y;
            if (sscanf(line,"taps=%u",&t)==1) {
                if (b->action == SC_MAP_BURST && t>=2 && t<=20) b->taps = t;
                continue;
            }
            if (sscanf(line,"sample=%u,%u,%u",&t,&x,&y)==3) {
                unsigned n = b->sample_count;
                if (b->action == SC_MAP_SWIPE && n < SC_KEYMAP_SAMPLES &&
                        t && t < button_ms(b) && (!n || t > b->samples[n-1].ms) &&
                        x <= 65535 && y <= 65535)
                    b->samples[b->sample_count++] = (struct sc_keymap_sample){x,y,t};
                continue;
            }
        }
        // Optional metadata follows its legacy button line.
        unsigned action, ms = 0;
        if (sscanf(line, "gesture=%u,%f,%f,%u", &action, &nx, &ny, &ms) >= 3) {
            if (cur->button_count && action <= SC_MAP_SCRIPT && isfinite(nx) && isfinite(ny)) {
                struct sc_keymap_button *b = &cur->buttons[cur->button_count - 1];
                b->action = (enum sc_keymap_action) action;
                if (is_sequence(b)) b->sequence = (struct sc_sequence){0};
                b->taps = 3;
                b->sample_count = 0;
                b->timing_ms = 0;
                set_button_ms(b, ms);
                b->end_x = clampf(nx, 0.f, 1.f);
                b->end_y = clampf(ny, 0.f, 1.f);
            }
            continue;
        }
        if (sscanf(line, "lmb=%d,%f,%f", &enabled, &nx, &ny) == 3) {
            key = SC_KEYMAP_MOUSE_LEFT;
        } else if (sscanf(line, "rmb=%d,%f,%f", &enabled, &nx, &ny) == 3) {
            key = SC_KEYMAP_MOUSE_RIGHT;
        } else if (sscanf(line, "button=%u,%f,%f", &key, &nx, &ny) != 3) {
            continue;
        }
        if (enabled && key && cur->button_count < SC_KEYMAP_MAX_BUTTONS) {
            cur->buttons[cur->button_count++] = (struct sc_keymap_button) {
                .key = (SDL_Keycode) key,
                .nx = clampf(nx, 0.0f, 1.0f),
                .ny = clampf(ny, 0.0f, 1.0f),
            };
        }
    }
    fclose(f);

    for (size_t pi = 0; pi < loaded_count; ++pi) {
        for (size_t i = 0; i < km->profiles[pi].button_count; ++i) {
            const struct sc_keymap_button *b = &km->profiles[pi].buttons[i];
            if (is_sequence(b) && !b->sequence.count) return false;
        }
    }
    if (loaded_count > 0) {
        km->profile_count = loaded_count;
        km->current_profile = 0;
        if (active_id[0] || active_name[0]) {
            for (size_t i = 0; i < km->profile_count; ++i) {
                if (active_id[0] ? !strcmp(km->profiles[i].id, active_id)
                                 : !strcmp(km->profiles[i].name, active_name)) {
                    km->current_profile = i;
                    break;
                }
            }
        }
        sync_profile_to_working(km);
        return true;
    }
    return false;
}
