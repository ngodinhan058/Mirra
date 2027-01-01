static void
draw_trace(struct sc_keymap *km, const struct sc_screen *screen, SDL_Renderer *r,
           const struct sc_keymap_button *b, float s, bool highlight) {
    float x,y;
    frame_norm_to_renderer(screen,b->nx,b->ny,&x,&y);
    unsigned color = highlight ? 0x53F3BD : 0xB5A3FF;
    stamp(r,km->disc,x,y,10*s,10*s,color,255);
    stamp(r,km->disc,x,y,5*s,5*s,0x121B33,255);
    for (unsigned i=0; i<=b->sample_count; ++i) {
        bool end = i == b->sample_count;
        float nx = end ? b->end_x : b->samples[i].x/65535.f;
        float ny = end ? b->end_y : b->samples[i].y/65535.f;
        float ex,ey;
        frame_norm_to_renderer(screen,nx,ny,&ex,&ey);
        SDL_SetRenderDrawColor(r,color>>16,(color>>8)&255,color&255,240);
        SDL_RenderLine(r,x,y,ex,ey);
        SDL_RenderLine(r,x,y+s,ex,ey+s);
        x = ex;
        y = ey;
    }
    if (b == &km->recording) {
        stamp(r,km->disc,x,y,24*s,24*s,0xFFCC61,255);
        stamp(r,km->disc,x,y,19*s,19*s,0x121B33,245);
    }
}

static void
draw_editor_action(struct sc_keymap *km, SDL_Renderer *r, SDL_FRect rect,
                   bool done, bool hover, float s) {
    float x = rect.x+rect.w/2, y = rect.y+rect.h/2;
    unsigned color = done ? 0x58E8C8 : 0xC3B8FF;
    stamp(r,km->disc,x,y+s,rect.w+3*s,rect.h+3*s,0x040C1D,160);
    stamp(r,km->disc,x,y,rect.w,rect.h,color,255);
    stamp(r,km->disc,x,y,rect.w-2*s,rect.h-2*s,
          hover ? (done ? 0x145D59 : 0x514789) : 0x111C34,255);
    SDL_SetRenderDrawColor(r,color>>16,(color>>8)&255,color&255,255);
    // Draw the pencil and checkmark independently of the installed font.
    if (done) {
        for (int i = 0; i < 2; ++i) {
            SDL_RenderLine(r,x-6*s,y-s+i*s,x-2*s,y+3*s+i*s);
            SDL_RenderLine(r,x-2*s,y+3*s+i*s,x+6*s,y-5*s+i*s);
        }
    } else {
        const SDL_FPoint pencil[] = {
            {x-6*s,y+6*s}, {x-5*s,y+2*s}, {x+3*s,y-6*s},
            {x+6*s,y-3*s}, {x-2*s,y+5*s}, {x-6*s,y+6*s},
        };
        SDL_RenderLines(r,pencil,ARRAY_LEN(pencil));
        SDL_RenderLine(r,x+s,y-4*s,x+4*s,y-s);
        SDL_RenderLine(r,x-5*s,y+3*s,x-3*s,y+5*s);
        SDL_RenderLine(r,x-5*s,y+4*s,x-4*s,y+5*s);
    }
}

static void
draw_editor(struct sc_keymap *km, const struct sc_screen *screen,
            SDL_Renderer *r, float s, float ts, float mx, float my) {
    struct editor_box box = editor_box(km,screen,s);
    if (!box.title) return;
    bool pending = km->rebind_target != SC_KEYMAP_REBIND_NONE;
    if (!pending) {
        if (!box.fixed)
            draw_editor_action(km,r,box.rebind,false,pt_in_rect(mx,my,box.rebind),s);
        draw_editor_action(km,r,box.done,true,pt_in_rect(mx,my,box.done),s);
    }
    for (int row = 0; row < (pending || box.sequence ? 1 : box.rows); ++row) {
        SDL_FRect bar = box.bars[row];
        float x = bar.x, y = bar.y + bar.h/2, right = x+bar.w;
        bool hot = pt_in_rect(mx,my,bar);
        bool active = km->drag_target == SC_KEYMAP_DRAG_SLIDER && km->slider_row == row;
        fill_rounded_rect(r,bar,10*s,14,24,46,248);
        if (active || hot || pending) draw_rounded_rect(r,bar,10*s,83,243,212,225);
        else draw_rounded_rect(r,bar,10*s,115,143,184,220);
        if (pending) {
            draw_ui_text(km,r,km->font_sm,x+(bar.w-84*s)/2,y,"Nhập phím",255,255,255,255,ts);
            fill_rounded_rect(r,(SDL_FRect){right-84*s,y-10*s,56*s,20*s},6*s,42,60,93,255);
            draw_ui_text(km,r,km->font_sm,right-56*s,y,"Gán Esc",173,216,255,255,ts);
            draw_ui_text(km,r,km->font_lg,right-14*s,y,"×",83,243,212,255,ts);
            return;
        }
        if (box.sequence) {
            draw_ui_text(km,r,km->font_sm,x+bar.w/2,y,box.title,164,245,226,255,ts);
            return;
        }
        char label[64];
        int value = box.values[row];
        if (box.burst)
            snprintf(label,sizeof(label),row ? "%d lần" : "%d ms",value);
        else if (km->selected_tool == SC_KEYMAP_DRAG_AIM)
            snprintf(label,sizeof(label),"%c  %.1f×",row ? 'Y' : 'X',value/10.f);
        else if (km->selected_tool == SC_KEYMAP_DRAG_CAMERA)
            snprintf(label,sizeof(label),"Tốc độ  %.1f×",value/10.f);
        else if (km->selected_tool == SC_KEYMAP_DRAG_JOYSTICK)
            snprintf(label,sizeof(label),"Bán kính  %d%%",value);
        else snprintf(label,sizeof(label),"%s  %d ms",box.title,value);
        draw_ui_text(km,r,km->font_sm,x+bar.w/2,y-4*s,label,
                     241,247,255,255,ts);
        if (hot && (mx < x+24*s || mx > right-24*s))
            stamp(r,km->disc,mx < x+24*s ? x+13*s : right-13*s,y,21*s,21*s,0x344C70,255);
        draw_ui_text(km,r,km->font_lg,x+13*s,y-s,"−",208,227,255,255,ts);
        draw_ui_text(km,r,km->font_lg,right-13*s,y-s,"+",208,227,255,255,ts);
        float w = bar.w-56*s;
        if (w <= 0) continue;
        float t = row && box.burst ? (value-2)/18.f : (value-box.min)/(float)(box.max-box.min);
        float start = x+28*s, cy = y+7*s;
        unsigned tint = row ? 0xB7A7FF : 0x53EBCB;
        stamp(r,km->wide_keycap,x+bar.w/2,cy,w,3*s,0x465979,255);
        stamp(r,km->wide_keycap,start+w*t/2,cy,w*t,3*s,tint,255);
        float d = (active || hot ? 10 : 8)*s;
        stamp(r,km->disc,start+w*t,cy,d,d,0xF4FAFF,255);
    }
}

// Keep the title and message aligned to the leading edge, as in MirraDialog.
static void
discard_line(struct sc_keymap *km, SDL_Renderer *r, TTF_Font *font,
             float x, float y, float zoom, const char *text, SDL_Color color, bool centered) {
    int width = 0;
    if (font && km->text_engine) {
        if (!centered) TTF_GetStringSize(font, text, 0, &width, NULL);
        SDL_SetRenderScale(r, zoom, zoom);
        draw_ui_text(km, r, font, x/zoom + width/2.f, y/zoom, text,
                     color.r, color.g, color.b, 255, 1);
    } else {
        if (!centered) x += strlen(text)*4*zoom;
        draw_ui_text(km, r, NULL, x, y, text,
                     color.r, color.g, color.b, 255, zoom);
    }
}

// The standalone player has no WPF owner. Match MirraDialog inside the
// video window, retaining the live frame behind its translucent backdrop.
static void
draw_discard(struct sc_keymap *km, SDL_Renderer *r, struct discard_layout box) {
    float s = box.scale;
    if (s <= 0) return;
    float x = box.card.x, y = box.card.y;
    SDL_SetRenderDrawColor(r, 7, 13, 35, 125);
    SDL_RenderFillRect(r, NULL);
    SDL_FRect shadow = {x-3*s, y, 414*s, 206*s};
    fill_rounded_rect(r, shadow, 21*s, 8, 14, 32, 45);
    fill_rounded_rect(r, box.card, 18*s, 255, 255, 255, 255);
    draw_rounded_rect(r, box.card, 18*s, 218, 225, 244, 255);
    SDL_FRect badge = {x+24*s, y+23*s, 38*s, 38*s};
    fill_rounded_rect(r, badge, 12*s, 255, 233, 239, 255);
    const SDL_FPoint arrow[] = {
        {x+35*s,y+34*s}, {x+35*s,y+41*s}, {x+42*s,y+41*s},
        {x+35*s,y+41*s}, {x+42*s,y+34*s}, {x+47*s,y+34*s},
        {x+50*s,y+36*s}, {x+51*s,y+39*s}, {x+50*s,y+42*s}, {x+37*s,y+52*s}
    };
    SDL_SetRenderDrawColor(r, 193, 36, 72, 255);
    SDL_RenderLines(r, arrow, ARRAY_LEN(arrow));
    SDL_FRect focus = km->discard_focused ? box.discard : box.keep;
    focus.x -= 3*s; focus.y -= 3*s; focus.w += 6*s; focus.h += 6*s;
    draw_rounded_rect(r, focus, 15*s, 90, 95, 235, 255);
    bool pressed = km->discard_key || km->discard_pressed;
    fill_rounded_rect(r, box.keep, 12*s, 227, 231, 255, 255);
    fill_rounded_rect(r, box.discard, 12*s, 189, 40, 73, 255);
    if (pressed)
        fill_rounded_rect(r, km->discard_focused ? box.discard : box.keep,
                          12*s, 7, 13, 35, 35);

    // Scale the existing fonts with the card on narrow portrait windows.
    float sx, sy;
    SDL_GetRenderScale(r, &sx, &sy);
    float font_scale = km->font_md ? TTF_GetFontSize(km->font_md) / 14.f : 1.f;
    float zoom = s / font_scale;
    bool vi = km->text_engine && km->font_md && km->font_lg;
    SDL_Color ink = {20, 32, 67, 255}, secondary = {69, 88, 132, 255};
    discard_line(km, r, km->font_lg, x+74*s, y+42*s, zoom,
                 vi ? "Bỏ các thay đổi?" : "Discard changes?", ink, false);
    discard_line(km, r, km->font_md, x+24*s, y+84*s, zoom,
                 vi ? "Mirra sẽ khôi phục tất cả cấu hình về lúc bạn bắt đầu"
                    : "Mirra will restore the previous layouts.", secondary, false);
    discard_line(km, r, km->font_md, x+24*s, y+105*s, zoom,
                 vi ? "chỉnh sửa. Những thay đổi chưa lưu sẽ bị mất."
                    : "Unsaved changes will be lost.", secondary, false);
    discard_line(km, r, km->font_md, x+112*s, y+156*s, zoom,
                 vi ? "Tiếp tục chỉnh" : "Keep editing", (SDL_Color){66, 65, 245, 255}, true);
    discard_line(km, r, km->font_md, x+296*s, y+156*s, zoom,
                 vi ? "Bỏ thay đổi" : "Discard", (SDL_Color){255, 255, 255, 255}, true);
    SDL_SetRenderScale(r, sx, sy);
}
