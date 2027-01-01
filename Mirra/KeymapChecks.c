// Standalone SDL smoke test. Run from a disposable test directory.
#include "screen.h"
#include "util/sdl.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define CHECK(condition) do { if (!(condition)) { \
    fprintf(stderr, "Check failed on line %d: %s\n", __LINE__, #condition); exit(1); \
} } while (0)

static struct sc_screen screen;
static struct sc_controller controller;
static struct sc_control_msg events[32];
static size_t count;

bool sc_controller_push_msg(struct sc_controller *c, const struct sc_control_msg *msg) {
    CHECK(c == &controller);
    CHECK(count < sizeof(events) / sizeof(events[0]));
    events[count++] = *msg;
    return true;
}
float sc_sdl_get_window_pixel_density(SDL_Window *w) { (void) w; return 1; }
bool sc_sdl_set_mouse_look(SDL_Window *w, bool active) { (void) w; (void) active; return true; }
bool sc_screen_content_contains(struct sc_screen *s, float x, float y) {
    return x>=0 && y>=0 && x<s->rect.w && y<s->rect.h;
}
struct sc_point sc_screen_convert_window_to_frame_coords(struct sc_screen *s, float x, float y) {
    (void) s;
    return (struct sc_point){x,y};
}
static SDL_Renderer *intro_renderer;
void sc_screen_request_render(struct sc_screen *s) {
    if (intro_renderer) sc_keymap_render(&s->keymap, s, intro_renderer);
}
void sc_screen_toggle_stretch(struct sc_screen *s) { (void) s; }

static void click(uint8_t btn, float x, float y, int clicks) {
    SDL_MouseButtonEvent e = {.button=btn, .x=x, .y=y, .clicks=clicks};
    e.type = SDL_EVENT_MOUSE_BUTTON_DOWN;
    CHECK(sc_keymap_handle_mouse_button(&screen.keymap,&e,&screen,&controller));
    e.type = SDL_EVENT_MOUSE_BUTTON_UP;
    CHECK(sc_keymap_handle_mouse_button(&screen.keymap,&e,&screen,&controller));
}
static void drag(float x, float y, float end_x, float end_y, unsigned ms) {
    SDL_MouseButtonEvent e = {.button=SDL_BUTTON_LEFT,.x=x,.y=y,.clicks=1,
        .type=SDL_EVENT_MOUSE_BUTTON_DOWN,.timestamp=1000ULL*SDL_NS_PER_MS};
    CHECK(sc_keymap_handle_mouse_button(&screen.keymap,&e,&screen,&controller));
    CHECK(screen.keymap.drag_target == SC_KEYMAP_DRAG_RECORD);
    e.type=SDL_EVENT_MOUSE_BUTTON_UP;
    e.x=end_x;
    e.y=end_y;
    e.timestamp+=ms*(uint64_t)SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_button(&screen.keymap,&e,&screen,&controller));
    CHECK(screen.keymap.rebind_is_new);
}
static bool button(uint8_t btn, bool down) {
    SDL_MouseButtonEvent event = {.button=btn, .x=340, .y=280, .clicks=1,
        .type=down ? SDL_EVENT_MOUSE_BUTTON_DOWN : SDL_EVENT_MOUSE_BUTTON_UP};
    return sc_keymap_handle_mouse_button(&screen.keymap,&event,&screen,&controller);
}
static void toggle_view(void) {
    SDL_KeyboardEvent key = {.type=SDL_EVENT_KEY_DOWN, .key=screen.keymap.aim.toggle_key};
    CHECK(sc_keymap_handle_key(&screen.keymap,&key,&screen,&controller));
    key.type=SDL_EVENT_KEY_UP;
    CHECK(sc_keymap_handle_key(&screen.keymap,&key,&screen,&controller));
}
static int find_key(SDL_Keycode key) {
    struct sc_keymap *km = &screen.keymap;
    for (size_t i=0;i<km->button_count;++i) if (km->buttons[i].key==key) return (int)i;
    return -1;
}
static void render(SDL_Renderer *r, SDL_Surface *image, const char *path) {
    for (int y=0; y<image->h; y++) {
        SDL_SetRenderDrawColor(r,74+y/14,9+y/30,41+y/40,255);
        SDL_RenderLine(r,0,y,image->w,y);
    }
    sc_keymap_render(&screen.keymap,&screen,r);
    SDL_RenderPresent(r);
    CHECK(SDL_SavePNG(image,path));
}
static void key_event(SDL_Keycode key, bool down) {
    SDL_KeyboardEvent e = {.key=key, .type=down ? SDL_EVENT_KEY_DOWN : SDL_EVENT_KEY_UP};
    CHECK(sc_keymap_handle_key(&screen.keymap, &e, &screen, &controller));
}
static void stroke(SDL_Keycode key) {
    key_event(key, true);
    key_event(key, false);
}
static void standalone_prompt(SDL_Renderer *renderer, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    km->docked = false;
    size_t saved = km->button_count;
    sc_keymap_command(&screen,2,0);
    km->button_count--;
    stroke(SDLK_ESCAPE);
    CHECK(km->confirm_discard && !km->discard_focused);
    render(renderer,image,"DiscardStandalone.png");
    click(SDL_BUTTON_LEFT,120,110,1);
    click(SDL_BUTTON_RIGHT,816,361,1);
    stroke(SDLK_F10);
    CHECK(km->confirm_discard && !count);
    stroke(SDLK_RETURN);
    CHECK(!km->confirm_discard && km->edit_mode && km->button_count == saved-1);
    stroke(SDLK_ESCAPE);
    stroke(SDLK_TAB);
    CHECK(km->discard_focused);
    stroke(SDLK_ESCAPE);
    CHECK(!km->confirm_discard && km->edit_mode);
    stroke(SDLK_ESCAPE);
    CHECK(!km->discard_focused);
    SDL_MouseButtonEvent press = {.button=SDL_BUTTON_LEFT, .x=816, .y=361,
                                  .type=SDL_EVENT_MOUSE_BUTTON_DOWN};
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    press.type = SDL_EVENT_MOUSE_BUTTON_UP;
    press.x = 630;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    CHECK(km->confirm_discard);
    click(SDL_BUTTON_LEFT,630,361,1);
    CHECK(!km->confirm_discard && km->edit_mode);
    stroke(SDLK_ESCAPE);
    stroke(SDLK_RIGHT);
    key_event(SDLK_RETURN,true);
    sc_keymap_release_all(km,&screen,&controller);
    key_event(SDLK_RETURN,false);
    CHECK(km->confirm_discard && !km->discard_focused);
    stroke(SDLK_TAB);
    stroke(SDLK_RETURN);
    CHECK(!km->confirm_discard && !km->edit_mode && km->button_count==saved);

    // Docked players without the host confirmation capability use the same
    // fallback and must not simultaneously request a second WPF dialog.
    km->docked = true;
    km->host_confirm = false;
    sc_keymap_command(&screen,2,0);
    sc_keymap_command(&screen,29,0);
    SDL_FRect old = screen.rect;
    screen.rect = (SDL_FRect){0,0,330,610};
    render(renderer,image,"DiscardNarrow.png");
    CHECK(!(atoi(km->last_sidebar_state+11) & 65536));
    click(SDL_BUTTON_LEFT,234,347,1);
    CHECK(!km->confirm_discard && !km->edit_mode && !count);
    screen.rect = old;
    km->host_confirm = true;
    puts("PASS standalone and legacy docked discard dialog, mouse, focus loss, keys, portrait");
}

static void cancel_edits(SDL_Renderer *renderer, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    size_t len, after_len;
    void *before = SDL_LoadFile("fixture.ini",&len);
    CHECK(before && km->profile_count == 2 && !km->edit_mode);
    bool was_active = km->active;
    sc_keymap_command(&screen,2,0);
    CHECK(km->before_edit && km->edit_mode);
    struct sc_keymap_profile profiles[2];
    memcpy(profiles,km->profiles,sizeof(profiles));
    click(SDL_BUTTON_LEFT,772,244,1);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_NONE);
    click(SDL_BUTTON_LEFT,772,244,2);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY);
    stroke(SDLK_T);
    CHECK(km->aim.toggle_key == SDLK_T);
    click(SDL_BUTTON_LEFT,819,195,1);
    CHECK(km->aim.sensitivity > 1);
    render(renderer,image,"AimCompact.png");
    click(SDL_BUTTON_LEFT,288,440,1);
    click(SDL_BUTTON_LEFT,358,539,1);
    CHECK(km->joy.radius > .13f);
    render(renderer,image,"JoyCompact.png");
    sc_keymap_command(&screen,28,km->timing_token << 16);
    click(SDL_BUTTON_LEFT,1141,439,1);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_BUTTON);
    stroke(SDLK_H);
    CHECK(km->buttons[0].key == SDLK_H);
    sc_keymap_command(&screen,5,1);
    sc_keymap_command(&screen,14,0);
    sc_keymap_command(&screen,16,0);
    sc_keymap_command(&screen,17,'X');
    sc_keymap_command(&screen,18,0);
    CHECK(!strcmp(km->profiles[1].name,"X"));
    sc_keymap_command(&screen,15,0);
    CHECK(km->profile_count == 1);
    sc_keymap_command(&screen,16,0);
    sc_keymap_command(&screen,17,'Y');
    sc_keymap_command(&screen,18,1);
    CHECK(km->profile_count == 2 && !strcmp(km->profiles[1].name,"Y"));
    drag(180,125,290,225,180);
    stroke(SDLK_ESCAPE);
    CHECK(km->confirm_discard && km->rebind_is_new);
    render(renderer,image,"Pending.png");
    CHECK(atoi(km->last_sidebar_state+11) & 65536);
    sc_keymap_command(&screen,2,0);
    CHECK(km->edit_mode && km->confirm_discard);
    sc_keymap_command(&screen,30,0);
    CHECK(!km->confirm_discard && km->rebind_is_new);
    stroke(SDLK_J);
    CHECK(find_key(SDLK_J)>=0);
    sc_keymap_command(&screen,30,1);
    CHECK(km->edit_mode && find_key(SDLK_J)>=0);
    sc_keymap_command(&screen,29,0);
    CHECK(km->confirm_discard && km->edit_mode);
    sc_keymap_command(&screen,30,1);
    CHECK(!km->confirm_discard && !km->before_edit && !km->edit_mode);
    CHECK(km->active == was_active && km->profile_count == 2 && !km->current_profile);
    CHECK(!memcmp(profiles,km->profiles,sizeof(profiles)));
    CHECK(km->aim.toggle_key == SDLK_LALT && km->buttons[0].key == profiles[0].buttons[0].key);
    void *after = SDL_LoadFile("fixture.ini",&after_len);
    CHECK(after && len == after_len && !memcmp(before,after,len));
    SDL_free(before);
    SDL_free(after);
    sc_keymap_command(&screen,2,0);
    sc_keymap_command(&screen,14,0);
    char *path = km->config_path;
    km->config_path = "missing-directory/fixture.ini";
    sc_keymap_command(&screen,2,0);
    CHECK(km->save_failed && km->edit_mode && km->before_edit);
    km->config_path = path;
    stroke(SDLK_ESCAPE);
    sc_keymap_command(&screen,30,1);
    CHECK(!km->edit_mode && !km->save_failed && !memcmp(profiles,km->profiles,sizeof(profiles)));
    puts("PASS select vs rebind, Esc, keep editing, discard across profiles, file intact, failed save");
}
static void gestures(SDL_Renderer *renderer, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    km->button_count = 0;
    km->aim.toggle_key = SDLK_LALT;
    km->joy.nx = .18f;
    km->joy.ny = .72f;
    km->joy.radius = .14f;
    km->joy.enabled = true;
    sc_keymap_command(&screen, 2, 0);
    click(SDL_BUTTON_LEFT, 260, 384, 1);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_NONE);
    click(SDL_BUTTON_LEFT, 260, 384, 2);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_DIRECTION);
    stroke(SDLK_UP);
    CHECK(km->joy.key_up == SDLK_UP);
    SDL_Keycode keys[] = {SDLK_F7, SDLK_F8, SDLK_F9, SDLK_F10, SDLK_F11, SDLK_DELETE,
                          SDLK_BACKSPACE, SDLK_TAB, SDLK_KP_ENTER, SDLK_F24, SDLK_RCTRL};
    for (size_t i = 0; i < ARRAY_LEN(keys); ++i) {
        if (i==4) drag(600,380,1150,235,180);
        else sc_keymap_command(&screen,64 + (i < 6 ? 19 + (int)i : 6),-1);
        stroke(keys[i]);
        CHECK(km->edit_mode && km->buttons[i].key == keys[i]);
        km->buttons[i].nx = .28f + .11f * (i % 6);
        km->buttons[i].ny = i < 6 ? .67f : .84f;
    }
    SDL_Keycode buttons[] = {SC_KEYMAP_MOUSE_MIDDLE, 0x80000004, 0x80000005};
    for (int i = 0; i < 3; ++i) {
        sc_keymap_command(&screen,70,-1);
        click(i ? SDL_BUTTON_X1 + i - 1 : SDL_BUTTON_MIDDLE, 50, 50, 1);
        int idx = find_key(buttons[i]);
        CHECK(idx >= 0);
        km->buttons[idx].nx = .09f + i*.12f;
        km->buttons[idx].ny = .15f;
    }
    SDL_MouseWheelEvent wheels[] = {{.y=1}, {.y=-1}, {.x=-1}, {.x=1}};
    for (int i = 0; i < 4; ++i) {
        sc_keymap_command(&screen,70,-1);
        CHECK(sc_keymap_handle_mouse_wheel(km, &wheels[i], &screen));
        int idx = find_key(SC_KEYMAP_WHEEL_UP + i);
        CHECK(idx >= 0);
        km->buttons[idx].nx = .46f + i*.12f;
        km->buttons[idx].ny = .15f;
    }
    sc_keymap_command(&screen,70,-1);
    click(SDL_BUTTON_LEFT,754,346,1);
    CHECK(find_key(SDLK_ESCAPE) >= 0);
    km->buttons[4].end_x = 1150.f / 1448;
    km->buttons[4].end_y = 235.f / 610;
    render(renderer, image, "Gestures.png");
    sc_keymap_command(&screen, 2, 0);
    CHECK(sc_keymap_load(km) && km->button_count == 19 && km->joy.key_up == SDLK_UP);
    count = 0;
    stroke(SDLK_F7);
    CHECK(count == 2 && sc_keymap_tick(&screen, km->buttons[0].due) == -1 && count == 4);
    key_event(SDLK_F8, true);
    CHECK(count == 6 && sc_keymap_tick(&screen, km->buttons[1].due) == 110 && count == 8);
    key_event(SDLK_F8, false);
    CHECK(sc_keymap_tick(&screen, SDL_GetTicks()+5000) == -1 && count == 8);
    stroke(SDLK_F9);
    CHECK(count == 9 && km->active && km->buttons[2].pressed);
    CHECK(sc_keymap_tick(&screen, km->buttons[2].due) == -1 && count == 10);
    stroke(SDLK_F10);
    CHECK(!km->edit_mode && count == 11 && km->buttons[3].pressed);
    stroke(SDLK_F10);
    CHECK(count == 12 && !km->buttons[3].pressed);
    stroke(SDLK_F11);
    CHECK(sc_keymap_tick(&screen, km->buttons[4].started + 90) == 12);
    CHECK(sc_keymap_tick(&screen, km->buttons[4].started + 180) == -1);
    CHECK(count == 16 && events[15].inject_touch_event.action == AMOTION_EVENT_ACTION_UP);
    CHECK(abs(events[15].inject_touch_event.position.point.x - 1150) <= 1);
    key_event(SDLK_DELETE, true);
    CHECK(count == 16);
    key_event(SDLK_DELETE, false);
    CHECK(count == 18);
    count = 0;
    for (size_t i = 6; i < ARRAY_LEN(keys); ++i) stroke(keys[i]);
    stroke(SDLK_ESCAPE);
    for (int i = 0; i < 3; ++i) click(i ? SDL_BUTTON_X1+i-1 : SDL_BUTTON_MIDDLE, 60, 60, 1);
    for (int i = 0; i < 4; ++i) CHECK(sc_keymap_handle_mouse_wheel(km, &wheels[i], &screen));
    CHECK(count == 26);
    count = 0;
    stroke(SDLK_F10);
    key_event(SDLK_F8, true);
    stroke(SDLK_F11);
    stroke(SDLK_F9);
    sc_keymap_release_all(km, &screen, &controller);
    CHECK(count == 8 && sc_keymap_tick(&screen, SDL_GetTicks()+5000) == -1);
    for (size_t i = 0; i < km->button_count; ++i)
        CHECK(!km->buttons[i].pressed && !km->buttons[i].held && !km->buttons[i].due);
    sc_keymap_command(&screen, 2, 0);
    km->button_count = 0;
    km->joy.enabled = km->aim.enabled = false;
    for (int i = 0; i < SC_KEYMAP_MAX_BUTTONS; i++) {
        sc_keymap_command(&screen,70,-1);
        stroke(SDL_SCANCODE_TO_KEYCODE((4 + i)));
    }
    sc_keymap_command(&screen,83,-1);
    CHECK(km->button_count == 96 && km->rebind_target == SC_KEYMAP_REBIND_NONE);
    sc_keymap_command(&screen, 2, 0);
    CHECK(sc_keymap_load(km) && km->button_count == 96);
    for (size_t i = 0; i < km->button_count; i++) {
        count = 0;
        stroke(km->buttons[i].key);
        CHECK(count == 2);
    }
    puts("PASS gestures, wheel, extended buttons, keyboard, profile reload and focus loss");
}
static void timings(void) {
    struct sc_keymap *km = &screen.keymap;
    sc_keymap_command(&screen, 2, 0);
    km->button_count = 0;
    int tools[] = {0,0,19,20,21,22,24,40};
    int durations[] = {80,600,210,250,1300,2500,480,320};
    int increments[] = {0,0,10,14,65,25,48,32};
    SDL_Keycode keys[] = {SDLK_H,SDLK_J,SDLK_K,SDLK_L,SDLK_M,SDLK_N,SDLK_O,SC_KEYMAP_MOUSE_LEFT};
    int old = 0;
    for (size_t i=0; i<ARRAY_LEN(tools); ++i) {
        int x = 145*(i+1);
        if (i < 2) drag(x,305,x,171,durations[i]);
        else sc_keymap_command(&screen,64+tools[i],(305<<16)|x);
        if (keys[i] != SC_KEYMAP_MOUSE_LEFT) stroke(keys[i]);
        CHECK(km->timing_index == (int)i);
        sc_keymap_command(&screen,27,old);
        CHECK(km->timing_index == (int)i); // stale close from the previous selection
        old = km->timing_token << 16;
        for (int n=0; n<increments[i]; ++n) click(SDL_BUTTON_LEFT,x+70,346,1);
        CHECK(km->buttons[i].timing_ms == durations[i]);
    }
    sc_keymap_command(&screen, 27, old);
    CHECK(km->timing_index < 0);
    click(SDL_BUTTON_LEFT,145,171,1);
    CHECK(!km->rebind_target && km->timing_index == 0 && km->buttons[0].key == SDLK_H);
    sc_keymap_command(&screen, 2, 0);
    CHECK(sc_keymap_load(km));
    for (size_t i=0; i<ARRAY_LEN(keys); ++i) {
        int index = find_key(keys[i]);
        CHECK(index >= 0 && km->buttons[index].timing_ms == durations[i]);
    }
    for (int i=0; i<2; ++i) {
        count = 0;
        stroke(keys[i]);
        struct sc_keymap_button *b = &km->buttons[find_key(keys[i])];
        CHECK(sc_keymap_tick(&screen,b->started + durations[i]/2) == 12);
        CHECK(count == 2 && abs(events[1].inject_touch_event.position.point.y - 238) <= 1);
        CHECK(sc_keymap_tick(&screen,b->started + durations[i]-3) == 3);
        CHECK(sc_keymap_tick(&screen,b->started + durations[i]) == -1);
        CHECK(count == 5 && !b->pressed);
    }
    count = 0;
    stroke(SDLK_K);
    struct sc_keymap_button *b = &km->buttons[find_key(SDLK_K)];
    CHECK(sc_keymap_tick(&screen,b->started+209)==1 && count==2);
    CHECK(sc_keymap_tick(&screen,b->started+210)==-1 && count==4);
    key_event(SDLK_L,true);
    b = &km->buttons[find_key(SDLK_L)];
    CHECK(sc_keymap_tick(&screen,b->started+250)==250 && count==8);
    key_event(SDLK_L,false);
    stroke(SDLK_M);
    b = &km->buttons[find_key(SDLK_M)];
    CHECK(sc_keymap_tick(&screen,b->started+1299)==1 && b->pressed);
    CHECK(sc_keymap_tick(&screen,b->started+1300)==-1 && !b->pressed);
    stroke(SDLK_N);
    b = &km->buttons[find_key(SDLK_N)];
    CHECK(b->pressed && b->due && sc_keymap_tick(&screen,b->due)==-1 && !b->pressed);
    count = 0;
    stroke(SDLK_O);
    b = &km->buttons[find_key(SDLK_O)];
    CHECK(!count && b->due);
    CHECK(sc_keymap_tick(&screen,b->due)==-1 && count==2);
    km->aim.enabled = true;
    toggle_view();
    click(SDL_BUTTON_LEFT,500,300,1);
    b = &km->buttons[find_key(SC_KEYMAP_MOUSE_LEFT)];
    CHECK(b->pressed && b->due == b->started+320);
    CHECK(sc_keymap_tick(&screen,b->due)==-1 && !b->pressed);
    toggle_view();
    stroke(SDLK_O);
    sc_keymap_release_all(km,&screen,&controller);
    CHECK(sc_keymap_tick(&screen,SDL_GetTicks()+6000)==-1 && count==4);
    sc_keymap_command(&screen,5,1);
    CHECK(km->current_profile == 1 && km->timing_index == -1);
    sc_keymap_command(&screen,5,0);
    CHECK(km->buttons[find_key(SDLK_H)].timing_ms == 80);
    puts("PASS timing: 7 actions, 2 independent swipes, mouse, profiles, stale commands");
    FILE *legacy = fopen("fixture.ini", "w");
    CHECK(legacy);
    fputs("[profile:Old]\nbutton=104,0.2,0.5\ngesture=5,0.8,0.5\n"
          "button=106,0.1,0.2\ngesture=3,0.0,0.0,99999\n",legacy);
    CHECK(!fclose(legacy));
    CHECK(sc_keymap_load(km) && km->button_count == 2);
    count = 0;
    stroke(SDLK_H);
    b = &km->buttons[0];
    CHECK(b->action == SC_MAP_SWIPE && !b->timing_ms);
    CHECK(sc_keymap_tick(&screen,b->started+179)==1 && b->pressed);
    CHECK(sc_keymap_tick(&screen,b->started+180)==-1 && !b->pressed);
    stroke(SDLK_J);
    b = &km->buttons[1];
    CHECK(b->action == SC_MAP_LONG && b->due == b->started+650);
    CHECK(sc_keymap_tick(&screen,b->due)==-1 && !b->pressed);
    puts("PASS legacy gestures and fallback for out-of-range duration");
}
static void step_command(int kind,int ms,int x,int y,int ex,int ey) {
    sc_keymap_command(&screen,47,x | (y<<16));
    sc_keymap_command(&screen,48,ex | (ey<<16));
    sc_keymap_command(&screen,49,ms | (kind<<16));
}
static void sequence_checks(SDL_Renderer *r, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    sc_keymap_command(&screen,2,0);
    km->button_count = 0;
    km->joy.enabled = km->aim.enabled = km->camera.enabled = false;
    km->aim.toggle_key = SC_KEYMAP_MOUSE_RIGHT;
    sc_keymap_command(&screen,108,300 | (200<<16));
    click(SDL_BUTTON_RIGHT,300,200,1);
    CHECK(km->sequence_open && km->sequence_new);
    sc_keymap_command(&screen,51,km->timing_token);
    CHECK(km->button_count==0 && km->aim.toggle_key==SC_KEYMAP_MOUSE_RIGHT);
    km->aim.toggle_key = SDLK_LALT;
    sc_keymap_command(&screen,108,300 | (200<<16));
    stroke(SDLK_G);
    CHECK(km->sequence_open && km->sequence_new && km->buttons[0].action == SC_MAP_MACRO);
    int tok = km->timing_token;
    sc_keymap_command(&screen,2,0);
    CHECK(km->edit_mode);
    sc_keymap_command(&screen,46,tok);
    step_command(2,100,1000,2500,0,0);
    step_command(0,80,0,0,0,0);
    step_command(3,240,2000,5000,8000,5000);
    sc_keymap_command(&screen,50,(tok<<16) | (2<<8) | 3);
    CHECK(!km->sequence_open && km->buttons[0].sequence.count == 3);
    render(r,image,"MacroButton.png");
    click(SDL_BUTTON_LEFT,300,241,1);
    CHECK(km->sequence_open && !km->sequence_new);
    render(r,image,"MacroCanvas.png");
    CHECK(strstr(km->last_sidebar_state,":8:2:0:0:1448:610:0,2:100:1000:2500:0:0,0:80:0:0:0:0,3:240:2000:5000:8000:5000"));
    sc_keymap_command(&screen,51,tok);
    CHECK(km->sequence_open);
    tok = km->timing_token;
    sc_keymap_command(&screen,46,tok);
    step_command(3,200,12000,0,0,0);
    sc_keymap_command(&screen,50,(tok<<16) | (1<<8) | 1);
    CHECK(km->sequence_open && km->buttons[0].sequence.count==3);
    sc_keymap_command(&screen,51,tok);
    CHECK(!km->sequence_open && km->button_count==1);
    sc_keymap_command(&screen,109,700 | (200<<16));
    stroke(SDLK_H);
    CHECK(km->sequence_open);
    sc_keymap_command(&screen,51,km->timing_token);
    CHECK(!km->sequence_open && km->button_count==1);
    sc_keymap_command(&screen,109,700 | (200<<16));
    stroke(SDLK_H);
    tok = km->timing_token;
    sc_keymap_command(&screen,46,tok);
    step_command(1,40,7500,3000,0,0);
    sc_keymap_command(&screen,50,(tok<<16) | (1<<8) | 1);
    sc_keymap_command(&screen,2,0);
    CHECK(sc_keymap_load(km) && km->button_count==2 && km->buttons[1].action==SC_MAP_SCRIPT);
    CHECK(km->buttons[0].sequence.loops==2 && km->buttons[0].sequence.steps[2].end_x==8000);
    count = 0;
    stroke(SDLK_G);
    uint64_t now=km->buttons[0].started;
    CHECK(count==1 && sc_keymap_tick(&screen,now+100)==80 && count==2);
    CHECK(sc_keymap_tick(&screen,now+180)==12 && count==3);
    CHECK(sc_keymap_tick(&screen,now+300)==12 && count==4);
    CHECK(abs(events[3].inject_touch_event.position.point.x-724)<=1);
    CHECK(sc_keymap_tick(&screen,now+420)==100 && count==7);
    CHECK(abs(events[4].inject_touch_event.position.point.x-1158)<=1);
    stroke(SDLK_G);
    CHECK(count==8 && !km->buttons[0].due && events[7].inject_touch_event.action==AMOTION_EVENT_ACTION_UP);
    stroke(SDLK_H);
    CHECK(count==9 && sc_keymap_tick(&screen,km->buttons[1].due)==-1 && count==10);
    stroke(SDLK_G);
    sc_keymap_release_all(km,&screen,&controller);
    CHECK(count==12 && sc_keymap_tick(&screen,now+5000)==-1);
    count=0;
    puts("PASS macro/script transfer, cancel, invalid steps, reload, timing, repeat, stop, focus loss");
}
static void compact_editor(SDL_Renderer *r, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    sc_keymap_command(&screen,2,0);
    km->button_count = 0;
    km->joy.enabled = km->camera.enabled = false;
    km->aim.toggle_key = SDLK_LALT;
    km->aim.sensitivity = km->aim.sensitivity_y = 1;
    sc_keymap_command(&screen,72,724 | (305<<16));
    render(r,image,"CompactXY.png");
    SDL_MouseButtonEvent press = {.type=SDL_EVENT_MOUSE_BUTTON_DOWN,
        .button=SDL_BUTTON_LEFT,.x=724,.y=263};
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    CHECK(km->drag_target == SC_KEYMAP_DRAG_SLIDER && km->slider_row == 0);
    SDL_MouseMotionEvent move = {.x=756,.y=266};
    CHECK(sc_keymap_handle_mouse_motion(km,&move,&screen,&controller));
    press.type = SDL_EVENT_MOUSE_BUTTON_UP;
    press.x = move.x;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    CHECK(km->aim.sensitivity == 4 && km->aim.sensitivity_y == 1);
    click(SDL_BUTTON_LEFT,677,354,1);
    CHECK(km->aim.sensitivity_y == .9f && km->aim.sensitivity == 4);
    click(SDL_BUTTON_LEFT,677,305,1);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_AIM_KEY);
    stroke(SDLK_T);
    CHECK(km->aim.toggle_key == SDLK_T);
    click(SDL_BUTTON_LEFT,771,305,1);
    CHECK(km->selected_tool == SC_KEYMAP_DRAG_NONE && !km->button_count);
    // Letterboxed portrait canvas. Both rows fold inward at the corners.
    SDL_FRect full = screen.rect;
    screen.rect = (SDL_FRect){110,40,320,500};
    km->selected_tool = SC_KEYMAP_DRAG_AIM;
    km->aim.nx = km->aim.ny = .05f;
    click(SDL_BUTTON_LEFT,220,114,1);
    click(SDL_BUTTON_LEFT,220,150,1);
    CHECK(km->aim.sensitivity == 4 && km->aim.sensitivity_y == 1);
    render(r,image,"CompactTopLeft.png");
    click(SDL_BUTTON_LEFT,205,65,1);
    CHECK(km->selected_tool == SC_KEYMAP_DRAG_NONE && !km->button_count);
    km->selected_tool = SC_KEYMAP_DRAG_AIM;
    km->aim.nx = km->aim.ny = .95f;
    click(SDL_BUTTON_LEFT,320,430,1);
    click(SDL_BUTTON_LEFT,320,466,1);
    CHECK(km->aim.sensitivity == 3.9f && km->aim.sensitivity_y == .9f);
    render(r,image,"CompactBottomRight.png");
    click(SDL_BUTTON_LEFT,367,515,1);
    CHECK(km->selected_tool == SC_KEYMAP_DRAG_NONE && !km->button_count);
    screen.rect = full;
    sc_keymap_command(&screen,29,0);
    sc_keymap_command(&screen,30,1);
    CHECK(!km->edit_mode);
    puts("PASS compact X/Y drag, +/- buttons, pencil, done and portrait edge placement");
}
static void recorded_swipe(SDL_Renderer *r, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    sc_keymap_command(&screen,2,0);
    km->button_count = 0;
    km->joy.enabled = km->aim.enabled = false;
    // A small wobble still creates a tap, and the inline cancel removes only the draft.
    click(SDL_BUTTON_LEFT,280,150,1);
    CHECK(km->rebind_is_new && km->buttons[0].action==SC_MAP_TOUCH);
    click(SDL_BUTTON_LEFT,352,191,1);
    CHECK(!km->button_count && !km->rebind_target);
    SDL_MouseButtonEvent lost = {.type=SDL_EVENT_MOUSE_BUTTON_DOWN,
        .button=SDL_BUTTON_LEFT, .x=130,.y=200};
    CHECK(sc_keymap_handle_mouse_button(km,&lost,&screen,&controller));
    sc_keymap_release_all(km,&screen,&controller);
    lost.type = SDL_EVENT_MOUSE_BUTTON_UP;
    CHECK(sc_keymap_handle_mouse_button(km,&lost,&screen,&controller));
    CHECK(!km->button_count && !km->rebind_target);
    sc_keymap_command(&screen,70,1600 | (200<<16));
    CHECK(!km->button_count); // outside content
    sc_keymap_command(&screen,104,920 | (300<<16));
    sc_keymap_command(&screen,104,960 | (360<<16));
    CHECK(km->button_count == 1 && km->buttons[0].direct_mouse && !km->rebind_target);
    sc_keymap_command(&screen,106,1150 | (280<<16));
    CHECK(km->camera.enabled);
    sc_keymap_command(&screen,72,730 | (130<<16));
    click(SDL_BUTTON_LEFT,777,179,1);
    CHECK(km->aim.sensitivity_y > km->aim.sensitivity);
    sc_keymap_command(&screen,84,360 | (410<<16));
    CHECK(km->rebind_is_new);
    stroke(SDLK_F);
    click(SDL_BUTTON_LEFT,430,451,1);
    CHECK(km->buttons[1].timing_ms == 120);
    render(r,image,"Inline.png");
    SDL_MouseButtonEvent press = {.type=SDL_EVENT_MOUSE_BUTTON_DOWN,
        .button=SDL_BUTTON_LEFT, .x=200,.y=240,.timestamp=1000*SDL_NS_PER_MS};
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    CHECK(km->drag_target == SC_KEYMAP_DRAG_RECORD);
    SDL_MouseMotionEvent motion = {.x=300,.y=110,.timestamp=1100*SDL_NS_PER_MS};
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    motion.x = 390; motion.y = 190; motion.timestamp = 1400*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    press.type = SDL_EVENT_MOUSE_BUTTON_UP;
    press.x = 600; press.y = 215; press.timestamp = 1450*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    CHECK(km->button_count == 3 && km->rebind_is_new);
    sc_keymap_command(&screen,2,0);
    CHECK(km->edit_mode && km->rebind_is_new && km->button_count == 3);
    render(r,image,"Recorded.png");
    stroke(SDLK_J);
    sc_keymap_command(&screen,107,860 | (430<<16));
    stroke(SDLK_B);
    click(SDL_BUTTON_LEFT,907,471,1);
    CHECK(km->buttons[3].taps == 4);
    render(r,image,"Burst.png");
    sc_keymap_command(&screen,2,0);
    CHECK(sc_keymap_load(km) && km->camera.enabled && km->aim.sensitivity_y > km->aim.sensitivity);
    count = 0;
    click(SDL_BUTTON_LEFT,250,220,1);
    CHECK(count == 2 && abs(events[0].inject_touch_event.position.point.x - 960)<=1);
    struct sc_keymap_button *b = &km->buttons[find_key(SDLK_J)];
    CHECK(b->sample_count == 2 && b->timing_ms == 450);
    stroke(SDLK_J);
    CHECK(sc_keymap_tick(&screen,b->started+100)==12);
    CHECK(abs(events[3].inject_touch_event.position.point.y - 110)<=1);
    CHECK(sc_keymap_tick(&screen,b->started+250)==12);
    CHECK(abs(events[4].inject_touch_event.position.point.x - 345)<=1);
    CHECK(sc_keymap_tick(&screen,b->started+450)==-1);
    CHECK(!b->pressed && abs(events[6].inject_touch_event.position.point.x - 600)<=1);
    key_event(SDLK_UP,true);
    CHECK(sc_keymap_tick(&screen,km->camera.due)==12);
    CHECK(km->camera.y < km->camera.ny);
    key_event(SDLK_UP,false);
    CHECK(!km->camera.held && count==10);
    stroke(SDLK_B);
    b = &km->buttons[find_key(SDLK_B)];
    CHECK(b->taps == 4 && b->action == SC_MAP_BURST);
    CHECK(sc_keymap_tick(&screen,b->due)==110);
    CHECK(sc_keymap_tick(&screen,b->due)==110);
    CHECK(sc_keymap_tick(&screen,b->due)==-1 && count==18);
    sc_keymap_command(&screen,2,0);
    press.type = SDL_EVENT_MOUSE_BUTTON_DOWN;
    press.x = 120; press.y = 100; press.timestamp = 1000*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    for (unsigned i=1; i<=4000; ++i) {
        motion.timestamp = (1000ULL+i)*SDL_NS_PER_MS;
        motion.x = 120+i/10.f;
        CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    }
    press.x = 520; press.y = 190; press.timestamp = 5001ULL*SDL_NS_PER_MS;
    press.type = SDL_EVENT_MOUSE_BUTTON_UP;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    b = &km->buttons[km->rebind_index];
    CHECK(b->timing_ms == 4001 && b->sample_count <= SC_KEYMAP_SAMPLES);
    CHECK(b->sample_count > 100 && b->samples[0].ms < 100);
    for (unsigned i=1; i<b->sample_count; ++i) CHECK(b->samples[i].ms > b->samples[i-1].ms);
    click(SDL_BUTTON_LEFT,592,231,1);
    CHECK(km->button_count==4 && !km->rebind_target);
    press.type = SDL_EVENT_MOUSE_BUTTON_DOWN;
    press.x = 120; press.y = 100; press.timestamp = 1000ULL*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    motion.x = 220; motion.y = 170; motion.timestamp = 1100ULL*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    sc_keymap_tick(&screen,1140);
    motion.x = 320; motion.timestamp = 1500ULL*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    press.type = SDL_EVENT_MOUSE_BUTTON_UP;
    press.x = 400; press.y = 190; press.timestamp = 1600ULL*SDL_NS_PER_MS;
    CHECK(sc_keymap_handle_mouse_button(km,&press,&screen,&controller));
    b = &km->buttons[km->rebind_index];
    CHECK(b->sample_count == 3 && b->samples[1].ms == 492);
    CHECK(b->samples[1].x == b->samples[0].x && b->samples[1].y == b->samples[0].y);
    click(SDL_BUTTON_LEFT,472,231,1);
    CHECK(km->button_count==4 && !km->rebind_target);
    sc_keymap_command(&screen,2,0);
    puts("PASS burst, tool placement, direct LMB, camera, inline controls, timed curved swipe and reload");
}
static void orientation_checks(void) {
    struct sc_keymap *km = &screen.keymap;
    km->joy.enabled = true;
    km->joy.key_up = SDLK_W;
    km->joy.nx = km->joy.ny = .5f;
    km->aim.nx = km->aim.ny = .05f;
    km->aim.sensitivity = km->aim.sensitivity_y = 1;
    SDL_MouseMotionEvent motion = {.xrel=10};
    screen.orientation = SC_ORIENTATION_90;
    count = 0;
    toggle_view();
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    CHECK(count == 2 && km->aim.cur_nx == .05f);
    CHECK(abs(events[1].inject_touch_event.position.point.y -
              events[0].inject_touch_event.position.point.y + 10) <= 1);
    toggle_view();
    key_event(SDLK_W,true);
    CHECK(km->joy.cur_nx < .5f && km->joy.cur_ny == .5f);
    key_event(SDLK_W,false);
    screen.orientation = SC_ORIENTATION_FLIP_0;
    toggle_view();
    CHECK(sc_keymap_handle_mouse_motion(km,&motion,&screen,&controller));
    CHECK(km->aim.cur_nx < .05f && km->aim.cur_ny == .05f);
    toggle_view();
    screen.orientation = SC_ORIENTATION_0;
    CHECK(sc_keymap_load(km));
    count = 0;
    puts("PASS rotated WASD, flipped camera and edge sensitivity");
}
static void browser(SDL_Renderer *r, SDL_Surface *image) {
    struct sc_keymap *km = &screen.keymap;
    sc_keymap_command(&screen,2,0);
    km->button_count = 0;
    km->joy.enabled = true;
    km->joy.key_left = SDLK_A;
    drag(434,305,376,171,180);
    stroke(SDLK_A);
    drag(724,305,927,171,600);
    stroke(SDLK_1);
    int pick = km->timing_token << 16;
    sc_keymap_command(&screen,28,pick);
    CHECK(km->timing_index == 0 && km->rebind_target == SC_KEYMAP_REBIND_NONE);
    sc_keymap_command(&screen,28,pick | 1);
    CHECK(km->timing_index == 0);
    render(r,image,"Pair.png");
    CHECK(strstr(km->last_sidebar_state,":0,0:5:180:1:41,1:5:600:0:31"));
    click(SDL_BUTTON_LEFT,376,171,1);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_NONE);
    click(SDL_BUTTON_LEFT,376,171,2);
    CHECK(km->rebind_target == SC_KEYMAP_REBIND_BUTTON);
    sc_keymap_command(&screen,28,(km->timing_token << 16) | 1);
    CHECK(km->timing_index == 1 && km->rebind_target == SC_KEYMAP_REBIND_NONE);
    CHECK(km->buttons[0].key == SDLK_A && km->buttons[1].timing_ms == 600);
    while (km->button_count < 96) {
        size_t i = km->button_count++;
        km->buttons[i] = km->buttons[1];
        km->buttons[i].key = SDLK_PAGEUP;
        km->buttons[i].nx = .055f + .08f*(i%12);
        km->buttons[i].ny = .08f + .115f*(i/12);
        km->buttons[i].end_x = km->buttons[i].nx + .02f;
        km->buttons[i].end_y = km->buttons[i].ny + .03f;
    }
    sc_keymap_command(&screen,28,(km->timing_token << 16) | 95);
    render(r,image,"MaxPoints.png");
    CHECK(km->timing_index == 95 && strstr(km->last_sidebar_state,",95:5:600:1:50675570"));
    CHECK(strlen(km->last_sidebar_state)>1024 && strlen(km->last_sidebar_state)<4096);
    puts("PASS inspect points: A / 1, conflict, stale choice, 96 points");
}
static void app_message(const char *package, int cmd, int value) {
    sc_keymap_command(&screen,33,strlen(package));
    while (*package) sc_keymap_command(&screen,34,*package++);
    sc_keymap_command(&screen,cmd,value);
}

static void app_checks(void) {
    struct sc_keymap *km = &screen.keymap;
    SDL_CreateDirectory("Keymaps");
    char a[80], b[80];
    snprintf(a,sizeof(a),"test.zzz%llu",(unsigned long long)SDL_GetTicksNS());
    snprintf(b,sizeof(b),"test.hsr%llu",(unsigned long long)SDL_GetTicksNS());
    CHECK(!_putenv_s("MIRRA_APP_PROFILES","1"));
    sc_keymap_init(km,true,"fixture.ini");
    km->docked = km->host_confirm = true;
    CHECK(km->suspended && !km->active && !km->config_path);
    sc_keymap_command(&screen,2,0);
    CHECK(!km->edit_mode);
    app_message("../alien",35,1);
    CHECK(km->suspended && !km->config_path);
    app_message(a,35,1);
    CHECK(!km->active && !km->suspended && !km->button_count && !km->app_saved);
    sc_keymap_command(&screen,1,0);
    CHECK(!km->active);
    sc_keymap_command(&screen,2,0);
    sc_keymap_command(&screen,14,0);
    sc_keymap_command(&screen,29,0);
    sc_keymap_command(&screen,30,1);
    CHECK(!km->button_count && !km->edit_mode && !fopen(km->config_path,"r"));
    sc_keymap_command(&screen,2,0);
    sc_keymap_command(&screen,14,0);
    strcpy(km->rename_buf,"Unname-2");
    sc_keymap_command(&screen,18,2);
    CHECK(km->current_profile==1 && km->button_count && strcmp(km->profiles[0].id,km->profiles[1].id));
    char id[33];
    strcpy(id,km->profiles[1].id);
    strcpy(km->rename_buf,"Combat");
    sc_keymap_command(&screen,18,0);
    sc_keymap_command(&screen,2,0);
    CHECK(km->active && km->app_saved && !km->edit_mode);
    count = 0;
    SDL_KeyboardEvent key = {.type=SDL_EVENT_KEY_DOWN,.key=SDLK_W};
    CHECK(sc_keymap_handle_key(km,&key,&screen,&controller) && km->joy.active);
    key.key = km->aim.toggle_key;
    CHECK(sc_keymap_handle_key(km,&key,&screen,&controller) && km->aim.look_active);
    sc_keymap_command(&screen,36,0);
    CHECK(!km->active && !km->joy.active && !km->aim.look_active && !km->joy.up_held);
    sc_keymap_command(&screen,37,0);
    CHECK(km->active && !km->aim.look_active);
    sc_keymap_command(&screen,1,0);
    sc_keymap_command(&screen,36,0);
    sc_keymap_command(&screen,37,0);
    CHECK(!km->active);
    app_message(b,35,1);
    CHECK(!km->active && km->profile_count==1 && !strcmp(km->profiles[0].name,"Unname-1"));
    sc_keymap_command(&screen,2,0);
    strcpy(km->rename_buf,"Imported");
    app_message(a,38,1);
    CHECK(km->button_count && km->profile_count==2 && strcmp(km->profiles[1].id,id));
    app_message(a,35,1);
    CHECK(km->suspended && km->edit_mode && !strcmp(km->package,b));
    sc_keymap_command(&screen,2,0);
    CHECK(!km->active && !km->edit_mode && km->app_saved);
    app_message(a,35,1);
    CHECK(km->active && km->current_profile==1 && !strcmp(km->profiles[1].name,"Combat"));
    CHECK(!strcmp(km->profiles[1].id,id));
    sc_keymap_command(&screen,36,1);
    CHECK(!km->active && !km->package[0]);
    app_message(b,35,0);
    CHECK(!km->active && !strcmp(km->profiles[1].name,"Imported"));
    sc_keymap_command(&screen,1,0);
    CHECK(km->active);
    sc_keymap_command(&screen,2,0);
    CHECK(km->draft_active);
    sc_keymap_command(&screen,39,0);
    CHECK(!km->draft_active && km->edit_mode);
    sc_keymap_command(&screen,29,0);
    sc_keymap_command(&screen,30,1);
    CHECK(km->active && !km->edit_mode);
    sc_keymap_command(&screen,2,0);
    stroke(SDLK_F9);
    CHECK(!km->draft_active && km->edit_mode);
    sc_keymap_command(&screen,2,0);
    CHECK(!km->active && !km->edit_mode);
    sc_keymap_command(&screen,39,1);
    CHECK(!km->active);
    sc_keymap_command(&screen,2,0);
    CHECK(!km->draft_active);
    sc_keymap_command(&screen,39,1);
    sc_keymap_command(&screen,2,0);
    CHECK(km->active);
    puts("PASS keyboard switch, F9 draft, save, cancel and late events");
    sc_keymap_destroy(km);
    puts("PASS per-app isolation, discard, import, IDs, temporary F9, release, pinned edits, Home");
}

int main(void) {
    CHECK(SDL_Init(0));
    SDL_Surface *image = SDL_CreateSurface(1448,610,SDL_PIXELFORMAT_RGBA32);
    CHECK(image);
    SDL_Renderer *r = SDL_CreateSoftwareRenderer(image);
    CHECK(r);
    screen.controller = &controller;
    screen.video = true;
    screen.frame_size = (struct sc_size){1448,610};
    screen.rect = (SDL_FRect){0,0,1448,610};
    struct sc_keymap *km = &screen.keymap;
    FILE *sample = fopen("fixture.ini","w");
    CHECK(sample);
    fputs("active_profile=ZZZ\n[profile:ZZZ]\n"
          "joystick=1,0.1989,0.7220,0.1282,119,115,97,100\n"
          "aim=1,0.5332,0.4000,1.0000,1073742050\n"
          "lmb=1,0.8200,0.7200\nrmb=1,0.8900,0.8200\n"
          "button=1073742049,0.8849,0.8417\nbutton=113,0.8889,0.4804\n"
          "button=101,0.7444,0.8618\nbutton=32,0.9000,0.6500\nbutton=102,0.8192,0.7528\n"
          "[profile:hsr]\nbutton=50,0.3208,0.7931\n",sample);
    CHECK(!fclose(sample));
    sc_keymap_init(km,false,"fixture.ini");
    km->docked = true;
    km->point_list = true;
    km->host_confirm = true;
    CHECK(km->button_count==7 && find_key(SC_KEYMAP_MOUSE_LEFT)>=0 && find_key(SC_KEYMAP_MOUSE_RIGHT)>=0);
    standalone_prompt(r,image);
    cancel_edits(r,image);
    sc_keymap_command(&screen,2,0);
    // Animate the artwork on a still frame, with no synthetic touch or layout edits.
    screen.window_shown = true;
    intro_renderer = r;
    km->widget_motion = true;
    float joy_x = km->joy.nx, aim_y = km->aim.ny;
    sc_keymap_render(km, &screen, r);
    CHECK(km->widget_mode == 2 && km->widget_redraw && km->widget_until);
    CHECK(sc_keymap_tick(&screen,km->widget_redraw - 1) == 1);
    km->widget_until = SDL_GetTicks();
    CHECK(sc_keymap_tick(&screen,km->widget_redraw) == -1);
    CHECK(!km->widget_redraw && !km->widget_until && !count);
    CHECK(km->joy.nx == joy_x && km->aim.ny == aim_y);
    screen.window_shown = false;
    intro_renderer = NULL;
    km->widget_motion = false;
    puts("PASS keycap animation stops on still frames without changing input");
    render(r,image,"Keymap.png");
    click(SDL_BUTTON_LEFT,550,238,2);
    CHECK(km->rebind_is_new && km->button_count==8);
    render(r,image,"Binding.png");
    click(SDL_BUTTON_LEFT,570,310,2);
    CHECK(km->rebind_is_new && km->button_count==8);
    click(SDL_BUTTON_LEFT,622,279,1);
    km->buttons[find_key(SC_KEYMAP_MOUSE_LEFT)].nx = 550.f/1448;
    km->buttons[find_key(SC_KEYMAP_MOUSE_LEFT)].ny = 238.f/610;
    CHECK(km->button_count==7 && km->rebind_target==SC_KEYMAP_REBIND_NONE);
    click(SDL_BUTTON_LEFT,735,436,2);
    CHECK(km->rebind_is_new);
    click(SDL_BUTTON_RIGHT,1288,293,1);
    CHECK(km->button_count==7 && km->rebind_target==SC_KEYMAP_REBIND_NONE && find_key(SDLK_E)>=0);
    CHECK(!count);
    sc_keymap_command(&screen,2,0);
    CHECK(km->active);
    CHECK(!km->aim.look_active);
    CHECK(!button(SDL_BUTTON_LEFT,true) && !button(SDL_BUTTON_LEFT,false));
    CHECK(!button(SDL_BUTTON_RIGHT,true) && !button(SDL_BUTTON_RIGHT,false));
    CHECK(!count);
    toggle_view();
    CHECK(km->aim.look_active);
    click(SDL_BUTTON_LEFT,810,315,1);
    click(SDL_BUTTON_RIGHT,116,93,1);
    CHECK(count==4);
    for (size_t i=0;i<4;i++) {
        const struct sc_control_msg *msg = &events[i];
        int x = msg->inject_touch_event.position.point.x;
        int y = msg->inject_touch_event.position.point.y;
        CHECK(abs(x-(i<2?550:735))<=1 && abs(y-(i<2?238:436))<=1);
        CHECK(msg->inject_touch_event.action == (i%2 ? AMOTION_EVENT_ACTION_UP : AMOTION_EVENT_ACTION_DOWN));
    }
    CHECK(button(SDL_BUTTON_LEFT,true) && button(SDL_BUTTON_RIGHT,true));
    CHECK(count==6);
    toggle_view();
    CHECK(!km->aim.look_active && count==8);
    CHECK(events[6].inject_touch_event.action==AMOTION_EVENT_ACTION_UP);
    CHECK(events[7].inject_touch_event.action==AMOTION_EVENT_ACTION_UP);
    CHECK(button(SDL_BUTTON_LEFT,false) && button(SDL_BUTTON_RIGHT,false));
    CHECK(!button(SDL_BUTTON_LEFT,true));
    toggle_view();
    CHECK(!button(SDL_BUTTON_LEFT,false));
    CHECK(count==8);
    CHECK(button(SDL_BUTTON_RIGHT,true));
    sc_keymap_release_all(km,&screen,&controller);
    CHECK(!km->aim.look_active && button(SDL_BUTTON_RIGHT,false) && count==10);
    CHECK(!button(SDL_BUTTON_RIGHT,true) && !button(SDL_BUTTON_RIGHT,false));
    CHECK(sc_keymap_load(km) && km->button_count==7);
    CHECK(find_key(SC_KEYMAP_MOUSE_LEFT)>=0 && find_key(SC_KEYMAP_MOUSE_RIGHT)>=0);
    sc_keymap_command(&screen,2,0);
    click(SDL_BUTTON_LEFT,550,238,1);
    CHECK(km->rebind_target==SC_KEYMAP_REBIND_NONE && km->timing_index==find_key(SC_KEYMAP_MOUSE_LEFT));
    click(SDL_BUTTON_LEFT,550,238,2);
    CHECK(km->rebind_target==SC_KEYMAP_REBIND_BUTTON);
    SDL_KeyboardEvent key = {.type=SDL_EVENT_KEY_DOWN, .key=SDLK_G};
    CHECK(sc_keymap_handle_key(km,&key,&screen,&controller));
    CHECK(find_key(SDLK_G)>=0 && find_key(SC_KEYMAP_MOUSE_LEFT)<0);
    click(SDL_BUTTON_LEFT,735,436,2);
    key.key = SDLK_ESCAPE;
    CHECK(sc_keymap_handle_key(km,&key,&screen,&controller));
    CHECK(km->confirm_discard && km->edit_mode && km->rebind_target==SC_KEYMAP_REBIND_BUTTON);
    sc_keymap_command(&screen,30,0);
    CHECK(!km->confirm_discard && km->edit_mode && km->rebind_target==SC_KEYMAP_REBIND_BUTTON);
    click(SDL_BUTTON_LEFT,807,477,1);
    CHECK(!km->rebind_target);
    CHECK(find_key(SC_KEYMAP_MOUSE_RIGHT)>=0);
    sc_keymap_command(&screen,2,0);
    CHECK(sc_keymap_load(km) && find_key(SC_KEYMAP_MOUSE_LEFT)<0 && find_key(SDLK_G)>=0);
    // If a mouse button is the View switch, only the other button maps to a touch.
    km->aim.toggle_key=SC_KEYMAP_MOUSE_LEFT;
    CHECK(!button(SDL_BUTTON_RIGHT,true) && !button(SDL_BUTTON_RIGHT,false));
    click(SDL_BUTTON_LEFT,200,260,1);
    CHECK(km->aim.look_active && button(SDL_BUTTON_RIGHT,true));
    sc_keymap_command(&screen,1,0);
    CHECK(!km->active && !km->aim.look_active && button(SDL_BUTTON_RIGHT,false));
    CHECK(count==12 && events[11].inject_touch_event.action==AMOTION_EVENT_ACTION_UP);
    CHECK(!button(SDL_BUTTON_LEFT,true) && !button(SDL_BUTTON_LEFT,false));
    gestures(r,image);
    timings();
    sequence_checks(r,image);
    compact_editor(r,image);
    recorded_swipe(r,image);
    orientation_checks();
    browser(r,image);
    sc_keymap_destroy(km);
    app_checks();
    SDL_DestroyRenderer(r);
    SDL_DestroySurface(image);
    SDL_Quit();
    puts("PASS");
    return 0;
}
