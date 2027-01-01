// Windows-only integration test. No device, input injection or real profiles.
#include "screen.h"
#include "events.h"
#include "util/sdl.h"
#include <windows.h>
#include <stdio.h>

static struct sc_screen s;
static struct sc_controller controller;
static bool tap_down, aim_down, walk_down;

bool sc_controller_push_msg(struct sc_controller *c, const struct sc_control_msg *msg) {
    int action=msg->inject_touch_event.action;
    if (msg->inject_touch_event.pointer_id == SC_POINTER_ID_KEYMAP_JOYSTICK) {
        if (action==AMOTION_EVENT_ACTION_DOWN) walk_down=true;
        if (action==AMOTION_EVENT_ACTION_UP && walk_down) puts("CHECK walk");
    } else if (msg->inject_touch_event.pointer_id == SC_POINTER_ID_KEYMAP_AIM) {
        if (action==AMOTION_EVENT_ACTION_DOWN) aim_down=true;
        if (action==AMOTION_EVENT_ACTION_MOVE && aim_down &&
                msg->inject_touch_event.position.point.x > s.frame_size.width*0.56f) puts("CHECK move");
        if (action==AMOTION_EVENT_ACTION_UP && aim_down) puts("CHECK lift");
    } else {
        if (action==AMOTION_EVENT_ACTION_DOWN) tap_down=true;
        if (action==AMOTION_EVENT_ACTION_UP && tap_down) puts("CHECK tap");
    }
    fflush(stdout);
    return true;
}
bool sc_screen_content_contains(struct sc_screen *screen, float x, float y) { return true; }
struct sc_point sc_screen_convert_window_to_frame_coords(struct sc_screen *screen,float x,float y) {
    return (struct sc_point){x,y};
}
void sc_screen_request_render(struct sc_screen *screen) {}
void sc_screen_toggle_stretch(struct sc_screen *screen) {}

int main(void) {
    if (!SDL_Init(SDL_INIT_VIDEO)) return 1;
    s.window=sc_sdl_create_window("Mirra test",0,0,320,240,
        SDL_WINDOW_HIDDEN | SDL_WINDOW_BORDERLESS | SDL_WINDOW_RESIZABLE);
    if (!s.window || !sc_sdl_embedded(s.window)) return 2;
    s.renderer=SDL_CreateRenderer(s.window,"software");
    if (!s.renderer) return 3;
    s.controller=&controller;
    s.video=true;
    s.frame_size=(struct sc_size){640,480};
    s.rect=(SDL_FRect){0,0,640,480};
    struct sc_keymap *km=&s.keymap;
    sc_keymap_init(km,false,"input-test.ini");
    km->docked=true;
    km->show_overlay=false;
    km->aim.enabled=true;
    km->aim.toggle_key=SDLK_GRAVE;
    sc_sdl_show_window(s.window);
    SDL_StartTextInput(s.window);
    bool moved=false;
    Uint64 deadline=SDL_GetTicks()+45000;
    while(SDL_GetTicks()<deadline) {
        sc_keymap_render(km,&s,s.renderer);
        SDL_Event e;
        if (!SDL_WaitEventTimeout(&e,50)) continue;
        if (e.type==SDL_EVENT_QUIT || e.type==SDL_EVENT_WINDOW_CLOSE_REQUESTED) break;
        if (e.type==SC_EVENT_GAME_COMMAND) {
            sc_keymap_command(&s,e.user.code,(int)(intptr_t)e.user.data1);
            printf("CHECK command %d focus=%d raw=%d\n",e.user.code,
                   SDL_GetKeyboardFocus()==s.window,SDL_GetHintBoolean(SDL_HINT_WINDOWS_RAW_KEYBOARD,false));
            fflush(stdout);
        }
        if (e.type==SDL_EVENT_WINDOW_FOCUS_LOST) sc_keymap_release_all(km,&s,&controller);
        if (e.type==SDL_EVENT_KEY_DOWN && e.key.key==SDLK_LALT) {
            HWND child = SDL_GetPointerProperty(SDL_GetWindowProperties(s.window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, NULL);
            printf("CHECK Alt visible=%d foreground=%d focus=%d\n", IsWindowVisible(child),
                   GetAncestor(child, GA_ROOT)==GetForegroundWindow(), child==GetFocus());
            fflush(stdout);
        }
        if (e.type==SDL_EVENT_KEY_DOWN || e.type==SDL_EVENT_KEY_UP)
            sc_keymap_handle_key(km,&e.key,&s,&controller);
        if (e.type==SDL_EVENT_MOUSE_BUTTON_DOWN || e.type==SDL_EVENT_MOUSE_BUTTON_UP)
            sc_keymap_handle_mouse_button(km,&e.button,&s,&controller);
        if (e.type==SDL_EVENT_MOUSE_MOTION) sc_keymap_handle_mouse_motion(km,&e.motion,&s,&controller);
        if(km->aim.look_active && !moved) {
            moved=true;
            POINT center;
            if(GetCursorPos(&center)) SetCursorPos(center.x+32,center.y+12);
        }
    }
    sc_keymap_release_all(km,&s,&controller);
    sc_keymap_destroy(km);
    SDL_DestroyRenderer(s.renderer);
    SDL_DestroyWindow(s.window);
    SDL_Quit();
    return 0;
}
