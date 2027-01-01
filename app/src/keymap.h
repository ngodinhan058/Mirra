#ifndef SC_KEYMAP_H
#define SC_KEYMAP_H

#include "common.h"

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <SDL3/SDL_events.h>
#include <SDL3/SDL_keycode.h>
#include <SDL3/SDL_render.h>
#include <SDL3_ttf/SDL_ttf.h>

#include "coords.h"

#define SC_KEYMAP_MAX_BUTTONS 96
#define SC_KEYMAP_MOUSE_LEFT  UINT32_C(0x80000001)
#define SC_KEYMAP_MOUSE_RIGHT UINT32_C(0x80000002)
#define SC_KEYMAP_MOUSE_MIDDLE UINT32_C(0x80000003)
#define SC_KEYMAP_WHEEL_UP    UINT32_C(0x80000101)
#define SC_KEYMAP_WHEEL_DOWN  UINT32_C(0x80000102)
#define SC_KEYMAP_WHEEL_LEFT  UINT32_C(0x80000103)
#define SC_KEYMAP_WHEEL_RIGHT UINT32_C(0x80000104)
#define SC_KEYMAP_MAX_PROFILES 12
#define SC_KEYMAP_PROFILE_NAME_LEN 32

#define SC_POINTER_ID_KEYMAP_JOYSTICK UINT64_C(-10)
#define SC_POINTER_ID_KEYMAP_CAMERA   UINT64_C(-12)
#define SC_POINTER_ID_KEYMAP_AIM      UINT64_C(-11)
#define SC_POINTER_ID_KEYMAP_BTN_BASE UINT64_C(-100)

struct sc_screen;
struct sc_controller;

struct sc_keymap_joystick {
    bool enabled;
    float nx;
    float ny;
    float radius;

    SDL_Keycode key_up;
    SDL_Keycode key_down;
    SDL_Keycode key_left;
    SDL_Keycode key_right;

    bool up_held;
    bool down_held;
    bool left_held;
    bool right_held;
    bool active;
    float cur_nx;
    float cur_ny;
};

struct sc_keymap_aim {
    bool enabled;
    float nx;
    float ny;
    float sensitivity, sensitivity_y;
    SDL_Keycode toggle_key;

    bool look_active;
    bool touch_down;
    float cur_nx;
    float cur_ny;
};

// Persisted numeric values. Keep aligned with commands 19..24 in GamePanel.
enum sc_keymap_action {
    SC_MAP_TOUCH, SC_MAP_DOUBLE, SC_MAP_REPEAT, SC_MAP_LONG,
    SC_MAP_TOGGLE, SC_MAP_SWIPE, SC_MAP_RELEASE, SC_MAP_BURST,
    SC_MAP_MACRO, SC_MAP_SCRIPT,
};

// Compact, value-owned samples keep profile copies and draft rollback independent.
#define SC_KEYMAP_SAMPLES 256
struct sc_keymap_sample {
    uint16_t x, y, ms;
};

struct sc_keymap_camera {
    bool enabled;
    float nx, ny, speed;
    uint8_t held;
    float x, y;
    uint64_t due;
};

// Sequence coordinates are hundredths of a percent in device space.
#define SC_SEQUENCE_MAX 64
enum sc_step_kind { SC_STEP_WAIT, SC_STEP_TAP, SC_STEP_HOLD, SC_STEP_SWIPE };
struct sc_sequence_step {
    uint16_t kind, ms, x, y, end_x, end_y;
};
struct sc_sequence {
    uint8_t count, loops;
    struct sc_sequence_step steps[SC_SEQUENCE_MAX];
};

struct sc_keymap_button {
    SDL_Keycode key;
    float nx;
    float ny;
    enum sc_keymap_action action;
    uint16_t timing_ms; // 0 selects the legacy behavior for this action
    float end_x, end_y;
    bool direct_mouse;
    uint8_t taps, remaining;
    uint16_t sample_count;
    union {
        struct sc_keymap_sample samples[SC_KEYMAP_SAMPLES];
        struct sc_sequence sequence;
    };
    uint8_t step_index;
    bool held;
    bool pressed;
    uint64_t due;
    uint64_t started;
    float x, y;
};

struct sc_keymap_profile {
    char id[33];
    char name[SC_KEYMAP_PROFILE_NAME_LEN];
    struct sc_keymap_joystick joy;
    struct sc_keymap_aim aim;
    struct sc_keymap_camera camera;
    struct sc_keymap_button buttons[SC_KEYMAP_MAX_BUTTONS];
    size_t button_count;
};

enum sc_keymap_drag_target {
    SC_KEYMAP_DRAG_NONE,
    SC_KEYMAP_DRAG_JOYSTICK,
    SC_KEYMAP_DRAG_JOYSTICK_RESIZE,
    SC_KEYMAP_DRAG_AIM,
    SC_KEYMAP_DRAG_BUTTON,
    SC_KEYMAP_DRAG_RECORD,
    SC_KEYMAP_DRAG_CAMERA,
    SC_KEYMAP_DRAG_SLIDER,
};

enum sc_keymap_rebind_target {
    SC_KEYMAP_REBIND_NONE,
    SC_KEYMAP_REBIND_BUTTON,
    SC_KEYMAP_REBIND_AIM_KEY,
    SC_KEYMAP_REBIND_DIRECTION,
};

struct sc_keymap {
    bool active;
    bool edit_mode;
    struct sc_keymap_snapshot *before_edit;
    bool confirm_discard;
    bool host_confirm;
    bool discard_focused;
    uint8_t discard_pressed; // 0 outside, 1 continue, 2 discard
    SDL_Keycode discard_key;
    bool save_failed;
    bool per_app, suspended, resume_active, app_saved, load_error;
    bool draft_active; // Applied with the layout on Save, never while editing.
    char package[181], incoming[181];
    int incoming_size, incoming_len;
    bool show_overlay;
    bool panel_on_left;
    bool toolbar_collapsed;
    bool docked;
    bool point_list; // host supports the extended edit-mode state
    bool widget_motion;
    uint8_t widget_mode;
    uint64_t widget_until;
    uint64_t widget_redraw;
    // Remember who consumed DOWN even if Alt, Esc or F9 changes mode before UP.
    uint32_t look_buttons;
    char last_sidebar_state[4096]; // profiles, selection and up to 96 point labels

    struct sc_keymap_joystick joy;
    struct sc_keymap_aim aim;
    struct sc_keymap_camera camera;
    struct sc_keymap_button buttons[SC_KEYMAP_MAX_BUTTONS];
    size_t button_count;

    struct sc_keymap_profile profiles[SC_KEYMAP_MAX_PROFILES];
    size_t profile_count;
    size_t current_profile;
    bool dropdown_open;
    bool toolbar_dropdown_open;

    bool renaming_profile;
    char rename_buf[SC_KEYMAP_PROFILE_NAME_LEN];

    char *config_path;

    // Edit mode interaction state
    enum sc_keymap_drag_target drag_target;
    enum sc_keymap_drag_target selected_tool;
    int slider_row;
    uint16_t sample_interval;
    bool recording_idle;
    struct sc_keymap_button recording;
    int drag_index;
    bool drag_moved;
    bool ignore_next_mouse_up;
    uint8_t captured_mouse_button;
    float drag_start_wx;
    float drag_start_wy;
    float drag_offset_nx;
    float drag_offset_ny;

    enum sc_keymap_rebind_target rebind_target;
    int rebind_index;
    bool rebind_is_new;
    int timing_index;
    uint16_t timing_token;
    bool sequence_open, sequence_new;
    int sequence_phase;
    struct sc_sequence pending_sequence;

    bool suppress_next_text_input;

    // Font rendering resources (lazy-initialized)
    bool ttf_attempted;
    TTF_TextEngine *text_engine;
    TTF_Font *font_sm;
    TTF_Font *font_md;
    TTF_Font *font_lg;
    SDL_Texture *disc;
    SDL_Texture *keycap;
    SDL_Texture *wide_keycap;
};

void
sc_keymap_init(struct sc_keymap *km, bool active, const char *config_path);

void
sc_keymap_destroy(struct sc_keymap *km);

void
sc_keymap_command(struct sc_screen *screen, int command, int value);

// Advance timed gestures on the SDL thread. Returns -1 when there is no work.
int
sc_keymap_tick(struct sc_screen *screen, uint64_t now);

void
sc_keymap_set_active(struct sc_keymap *km, bool active,
                     struct sc_screen *screen,
                     struct sc_controller *controller);

void
sc_keymap_set_edit_mode(struct sc_keymap *km, bool edit_mode,
                        struct sc_screen *screen,
                        struct sc_controller *controller);

void
sc_keymap_release_all(struct sc_keymap *km,
                      struct sc_screen *screen,
                      struct sc_controller *controller);

bool
sc_keymap_handle_key(struct sc_keymap *km, const SDL_KeyboardEvent *event,
                     struct sc_screen *screen,
                     struct sc_controller *controller);

bool
sc_keymap_handle_text_input(struct sc_keymap *km, const char *text,
                            struct sc_screen *screen);

bool
sc_keymap_handle_mouse_button(struct sc_keymap *km,
                              const SDL_MouseButtonEvent *event,
                              struct sc_screen *screen,
                              struct sc_controller *controller);

bool
sc_keymap_handle_mouse_motion(struct sc_keymap *km,
                              const SDL_MouseMotionEvent *event,
                              struct sc_screen *screen,
                              struct sc_controller *controller);

bool
sc_keymap_handle_mouse_wheel(struct sc_keymap *km,
                             const SDL_MouseWheelEvent *event,
                             struct sc_screen *screen);

void
sc_keymap_render(struct sc_keymap *km, const struct sc_screen *screen,
                 SDL_Renderer *renderer);

bool
sc_keymap_save(struct sc_keymap *km);

bool
sc_keymap_load(struct sc_keymap *km);

#endif
