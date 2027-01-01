// App-specific commands share the same SDL event queue as input and edits.
// Only a complete, validated Android package can select a file.
#include <errno.h>

static void
copy_layout(struct sc_keymap_profile *dest, const struct sc_keymap_profile *src,
            const char *name) {
    *dest = *src;
    new_profile_id(dest);
    snprintf(dest->name, sizeof(dest->name), "%.31s", name);
}

static void
suspend_app(struct sc_screen *screen) {
    struct sc_keymap *km = &screen->keymap;
    if (km->suspended) return;
    if (km->sequence_open) close_sequence(km,true);
    km->resume_active = km->active;
    sc_keymap_release_all(km, screen, screen->controller);
    km->active = false;
    km->suspended = true;
    km->look_buttons = 0;
    km->drag_target = SC_KEYMAP_DRAG_NONE;
    km->drag_index = -1;
    km->ignore_next_mouse_up = false;
    update_ime_bypass(km, screen);
}

static void
app_command(struct sc_screen *screen, int command, int value) {
    struct sc_keymap *km = &screen->keymap;
    switch (command) {
        case 39: // The editor switch sends the requested state, not a toggle.
            if (km->edit_mode && !km->suspended && !km->confirm_discard)
                km->draft_active = value != 0;
            return;
        case 33:
            km->incoming_size = value > 0 && value <= 180 ? value : 0;
            km->incoming_len = 0;
            return;
        case 34:
            if (km->incoming_len >= km->incoming_size || value < 1 || value > 127) {
                km->incoming_size = 0;
                return;
            }
            km->incoming[km->incoming_len++] = (char)value;
            return;
        case 36:
            suspend_app(screen);
            // A confirmed return to Home ends any temporary F9 override.
            if (value && !km->edit_mode) km->package[0] = '\0';
            return;
        case 37:
            if (!km->package[0] || km->load_error) return;
            km->suspended = false;
            if (!km->edit_mode) {
                bool enable = value ? value == 1 : km->resume_active;
                sc_keymap_set_active(km, km->app_saved && enable, screen, screen->controller);
            }
            return;
        case 35:
            suspend_app(screen);
            if (km->edit_mode) return;
            break;
        case 38:
            if (!km->edit_mode || km->suspended || km->confirm_discard ||
                    km->rebind_target != SC_KEYMAP_REBIND_NONE ||
                    km->profile_count >= SC_KEYMAP_MAX_PROFILES || !km->rename_buf[0]) return;
            break;
        default: return;
    }

    if (!km->incoming_size || km->incoming_size != km->incoming_len) return;
    km->incoming_size = 0;
    char *pkg = km->incoming;
    pkg[km->incoming_len] = '\0';
    const char *letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
    if (!strchr(pkg,'.')) return;
    for (int i = 0; i < km->incoming_len; i++) {
        if (strchr(letters, pkg[i])) continue;
        if (!i || pkg[i-1] == '.' || !strchr("0123456789_.", pkg[i]) || (!pkg[i+1] && pkg[i]=='.')) return;
    }
    char path[208];
    snprintf(path, sizeof(path), "Keymaps/p.%s.ini", pkg);
    if (command == 38) {
        for (size_t i = 0; i < km->profile_count; i++) {
            if (!strcmp(km->profiles[i].name, km->rename_buf)) return;
        }
        struct sc_keymap *other = calloc(1, sizeof(*other));
        if (!other) return;
        other->per_app = true;
        other->config_path = path;
        if (sc_keymap_load(other) && (size_t)value < other->profile_count) {
            sync_working_to_profile(km);
            km->current_profile = km->profile_count++;
            copy_layout(&km->profiles[km->current_profile], &other->profiles[value], km->rename_buf);
            sync_profile_to_working(km);
        }
        free(other);
        return;
    }

    free(km->config_path);
    km->config_path = strdup(path);
    strcpy(km->package, pkg);
    km->current_profile = 0;
    km->profile_count = 1;
    km->suppress_next_text_input = false;
    km->save_failed = false;
    km->app_saved = false;
    km->load_error = !km->config_path;
    if (km->config_path) {
        FILE *file = fopen(path, "r");
        if (file) {
            fclose(file);
            km->app_saved = sc_keymap_load(km);
            km->load_error = !km->app_saved;
        } else {
            km->load_error = errno != ENOENT;
        }
    }
    if (!km->app_saved) {
        profile_init_defaults(&km->profiles[0], "Unname-1", false);
        km->profiles[0].button_count = 0;
        km->profiles[0].joy.enabled = false;
        sync_profile_to_working(km);
    }
    km->suspended = km->load_error;
    km->resume_active = km->app_saved && value == 1;
    sc_keymap_set_active(km, km->resume_active, screen, screen->controller);
}
