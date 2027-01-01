// WPF sends a tool and a physical pixel position in one queued command.
// Convert through the same letterbox and rotation transform as SDL input.
static void
place_tool(struct sc_keymap *km, struct sc_screen *screen, int tool, int value) {
    float nx = .5f, ny = .5f;
    if (value != -1) {
        float scale = sc_sdl_get_window_pixel_density(screen->window);
        float x = (value & 65535) / scale, y = ((unsigned)value >> 16) / scale;
        if (!sc_screen_content_contains(screen,x,y) ||
                !window_to_frame_norm(screen,x,y,&nx,&ny)) return;
    }
    select_timing(km,-1);
    if (tool == 7) {
        km->joy.enabled = true;
        km->joy.nx = nx;
        km->joy.ny = ny;
        km->selected_tool = SC_KEYMAP_DRAG_JOYSTICK;
    } else if (tool == 8 || tool == 42) {
        nx = clampf(nx,.05f,.95f);
        ny = clampf(ny,.05f,.95f);
        if (tool == 8) {
            km->aim.enabled = true;
            km->aim.nx = nx;
            km->aim.ny = ny;
            km->selected_tool = SC_KEYMAP_DRAG_AIM;
        } else {
            km->camera.enabled = true;
            km->camera.nx = nx;
            km->camera.ny = ny;
            km->selected_tool = SC_KEYMAP_DRAG_CAMERA;
        }
    } else if (tool == 40 || tool == 41) {
        SDL_Keycode key = tool == 40 ? SC_KEYMAP_MOUSE_LEFT : SC_KEYMAP_MOUSE_RIGHT;
        size_t i = 0;
        while (i < km->button_count && km->buttons[i].key != key) ++i;
        if (i == SC_KEYMAP_MAX_BUTTONS) return;
        if (i == km->button_count || !km->buttons[i].direct_mouse) {
            if (i == km->button_count) ++km->button_count;
            km->buttons[i] = (struct sc_keymap_button){.key=key, .direct_mouse=true};
        }
        if (km->aim.toggle_key == key) km->aim.toggle_key = SDLK_LALT;
        const SDL_Keycode defaults[] = {SDLK_W, SDLK_A, SDLK_S, SDLK_D};
        for (int d = 0; d < 4; ++d) {
            if (*direction_key(km,d) == key) *direction_key(km,d) = defaults[d];
        }
        km->buttons[i].nx = nx;
        km->buttons[i].ny = ny;
        select_timing(km,(int)i);
    } else if ((tool == 6 || (tool >= 19 && tool <= 22) || tool == 24 || (tool >= 43 && tool <= 45))
               && km->button_count < SC_KEYMAP_MAX_BUTTONS) {
        add_new_button_at(km,nx,ny);
        struct sc_keymap_button *b = &km->buttons[km->rebind_index];
        b->action = tool == 6 ? SC_MAP_TOUCH : tool >= 43 ? SC_MAP_BURST + tool-43 : tool-18;
        b->taps = 3;
    }
}

struct editor_box {
    SDL_FRect bars[2], rebind, done;
    const char *title;
    int rows;
    int min, max, step;
    int values[2];
    bool fixed, burst, sequence;
};

static struct editor_box
editor_box(struct sc_keymap *km, const struct sc_screen *screen, float s) {
    struct editor_box box = {0};
    float x, y, radius, half_width;
    bool pending = km->rebind_target != SC_KEYMAP_REBIND_NONE;
    int index = pending ? km->rebind_index : km->timing_index;
    if (km->rebind_target == SC_KEYMAP_REBIND_DIRECTION ||
            km->selected_tool == SC_KEYMAP_DRAG_JOYSTICK) {
        frame_norm_to_renderer(screen,km->joy.nx,km->joy.ny,&x,&y);
        half_width = radius = joystick_pixel_radius(km,screen);
        box.title = "Bán kính";
        box.rows = 1;
        box.min = 5; box.max = 38; box.step = 1;
        box.values[0] = lroundf(km->joy.radius*100);
        box.fixed = true;
    } else if (km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY ||
               km->selected_tool == SC_KEYMAP_DRAG_AIM ||
               km->selected_tool == SC_KEYMAP_DRAG_CAMERA) {
        bool camera = km->selected_tool == SC_KEYMAP_DRAG_CAMERA;
        frame_norm_to_renderer(screen, camera ? km->camera.nx : km->aim.nx,
                                camera ? km->camera.ny : km->aim.ny,&x,&y);
        half_width = radius = (camera ? 38 : 28)*s;
        box.title = camera ? "Tốc độ" : "Độ nhạy";
        box.rows = camera ? 1 : 2;
        box.min = 2; box.max = 40; box.step = 1;
        box.values[0] = lroundf((camera ? km->camera.speed : km->aim.sensitivity)*10);
        box.values[1] = lroundf(km->aim.sensitivity_y*10);
        box.fixed = camera;
    } else if (index >= 0 && (size_t)index < km->button_count) {
        struct key_label labels[SC_KEYMAP_MAX_BUTTONS];
        layout_keys(km,screen,s,labels);
        x = labels[index].x;
        y = labels[index].y;
        half_width = labels[index].half_width;
        radius = 20*s;
        struct sc_keymap_button *b = &km->buttons[index];
        const struct timing_range *range = &timing_ranges[b->action];
        static const char *const titles[] = {
            "Giữ tối thiểu", "Chạm đôi", "Liên chạm", "Nhấn lâu", "Tự nhả", "Vuốt", "Độ trễ", "Chuỗi", "Sửa macro", "Sửa script"
        };
        box.title = titles[b->action];
        box.fixed = b->direct_mouse;
        box.burst = b->action == SC_MAP_BURST;
        box.sequence = is_sequence(b);
        box.rows = box.burst ? 2 : b->action != SC_MAP_SWIPE && !box.sequence;
        box.values[1] = b->taps;
        box.min = range->min_ms; box.max = range->max_ms;
        box.step = b->action == SC_MAP_TOGGLE ? 100 : 10;
        box.values[0] = button_ms(b);
    } else return box;
    if (pending) box.rows = 0;
    // The renderer and hit tests share the same four anchors. At a screen
    // edge move controls to the open side, leaving the key itself in place.
    const SDL_FRect bounds = screen->rect;
    float left = bounds.x + 3*s, right = bounds.x + bounds.w - 3*s;
    float top = bounds.y + 3*s, bottom = bounds.y + bounds.h - 3*s;
    float h = 30*s, gap = 6*s;
    float w = MIN((pending ? 172 : box.sequence ? 110 : box.rows == 2 ? 120 : 166)*s,
                  right-left);
    float bx = clampf(x-w/2,left,right-w);
    float above = y-radius-gap-h, below = y+radius+gap;
    if (box.rows == 2) {
        if (above < top) {
            above = MIN(below,bottom-2*h-gap);
            below = above+h+gap;
        } else if (below+h > bottom) {
            below = MAX(above,top+h+gap);
            above = below-h-gap;
        }
        box.bars[0] = (SDL_FRect){bx,above,w,h};
        box.bars[1] = (SDL_FRect){bx,below,w,h};
    } else if (pending || box.rows || box.sequence) {
        float by = below+h <= bottom || y < bounds.y+bounds.h/2 ? below : above;
        box.bars[0] = (SDL_FRect){bx,clampf(by,top,bottom-h),w,h};
    }
    if (pending) return box;

    float d = 26*s;
    float cy = clampf(y-d/2,top,bottom-d);
    float lx = x-half_width-gap-d, rx = x+half_width+gap;
    if (rx+d > right) {
        rx = lx;
        lx -= d+gap;
    } else if (lx < left) {
        lx = rx;
        rx += d+gap;
    }
    box.done = (SDL_FRect){clampf(rx,left,right-d),cy,d,d};
    if (!box.fixed) box.rebind = (SDL_FRect){clampf(lx,left,right-d),cy,d,d};
    return box;
}

static void
adjust_value(struct sc_keymap *km, const struct editor_box *box, int row, float x,
             float s, int step) {
    if (row < 0 || row >= box->rows) return;
    SDL_FRect bar = box->bars[row];
    if (bar.w <= 56*s) return;
    float fraction = clampf((x-bar.x-28*s)/(bar.w-56*s),0,1);
    if (row == 1 && box->burst) {
        int taps = step ? box->values[1]+step : 2+lroundf(fraction*18);
        km->buttons[km->timing_index].taps = MAX(2,MIN(20,taps));
        return;
    }
    int value = step ? box->values[row] + step*box->step :
        box->min + lroundf(fraction*(box->max-box->min)/box->step)*box->step;
    value = MAX(box->min, MIN(box->max,value));
    if (km->selected_tool == SC_KEYMAP_DRAG_JOYSTICK) km->joy.radius = value/100.f;
    else if (km->selected_tool == SC_KEYMAP_DRAG_CAMERA) km->camera.speed = value/10.f;
    else if (km->selected_tool == SC_KEYMAP_DRAG_AIM) {
        if (row) km->aim.sensitivity_y = value/10.f;
        else km->aim.sensitivity = value/10.f;
    } else if (km->timing_index >= 0) set_button_ms(&km->buttons[km->timing_index],value);
}

static bool
click_editor(struct sc_keymap *km, struct sc_screen *screen, float x, float y, float s) {
    struct editor_box box = editor_box(km,screen,s);
    if (!box.title) return false;
    bool pending = km->rebind_target != SC_KEYMAP_REBIND_NONE;
    if (!pending && pt_in_rect(x,y,box.done)) {
        select_timing(km,-1);
    } else if (!pending && !box.fixed && pt_in_rect(x,y,box.rebind)) {
        km->rebind_target = km->selected_tool == SC_KEYMAP_DRAG_AIM
            ? SC_KEYMAP_REBIND_AIM_KEY : SC_KEYMAP_REBIND_BUTTON;
        km->rebind_index = km->timing_index;
        km->rebind_is_new = false;
    } else {
        if (!pending && !box.rows && !box.sequence) return false;
        int row = box.rows == 2 && pt_in_rect(x,y,box.bars[1]) ? 1 : 0;
        SDL_FRect bar = box.bars[row];
        if (!pt_in_rect(x,y,bar)) return false;
        if (pending) {
            if (x >= bar.x+bar.w-28*s) finish_binding(km,0);
            else if (x >= bar.x+bar.w-84*s) finish_binding(km,SDLK_ESCAPE);
        } else if (box.sequence) {
            open_sequence(km,false);
        } else {
            int step = x < bar.x+24*s ? -1 : x > bar.x+bar.w-24*s ? 1 : 0;
            adjust_value(km,&box,row,x,s,step);
            if (!step) {
                km->drag_target = SC_KEYMAP_DRAG_SLIDER;
                km->slider_row = row;
                return true;
            }
        }
    }
    km->captured_mouse_button = SDL_BUTTON_LEFT;
    return true;
}
