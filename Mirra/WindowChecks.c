// Test child uses the same native message hook, without a device or a video stream.
#include "util/sdl.h"
#include <SDL3/SDL.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
int main(int argc, char **argv) {
    bool stall = false;
    for (int i = 1; i < argc; ++i)
        if (!strcmp(argv[i],"stall") || !strcmp(argv[i],"--serial=stall")) stall = true;
    if (!SDL_Init(SDL_INIT_VIDEO)) {fprintf(stderr,"init %s\n",SDL_GetError()); return 1;}
    SDL_Window *window = sc_sdl_create_window("Mirra test",0,0,320,240,SDL_WINDOW_HIDDEN | SDL_WINDOW_BORDERLESS | SDL_WINDOW_RESIZABLE);
    if (!window || !sc_sdl_embedded(window)) {fprintf(stderr,"attach %s\n",SDL_GetError());return 2;}
    sc_sdl_show_window(window);
    Uint64 deadline = SDL_GetTicks() + 15000;
    while (SDL_GetTicks() < deadline) {
        SDL_Event e;
        if (!SDL_WaitEventTimeout(&e,50)) continue;
        if (e.type == SDL_EVENT_QUIT || e.type == SDL_EVENT_WINDOW_CLOSE_REQUESTED) {
            if (stall) SDL_Delay(10000);
            break;
        }
    }
    SDL_DestroyWindow(window);
    SDL_Quit();
    return 0;
}
