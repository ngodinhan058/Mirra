// A script is compiled in Mirra to exactly the same bounded touch steps as a
// recording. No external interpreter, shell commands or global input hooks.
static bool
is_sequence(const struct sc_keymap_button *b) {
    return b->action == SC_MAP_MACRO || b->action == SC_MAP_SCRIPT;
}

static bool
valid_step(unsigned kind, unsigned ms, unsigned x, unsigned y, unsigned ex, unsigned ey) {
    return kind <= SC_STEP_SWIPE && ms && ms <= 30000 && x <= 10000 && y <= 10000
        && ex <= 10000 && ey <= 10000 && (kind != SC_STEP_TAP || ms == 40);
}

static bool
has_touch(const struct sc_sequence *seq) {
    for (unsigned i = 0; i < seq->count; ++i)
        if (seq->steps[i].kind != SC_STEP_WAIT) return true;
    return false;
}

static void
start_step(struct sc_keymap_button *b, size_t i, struct sc_controller *controller,
           struct sc_size size, uint64_t now) {
    const struct sc_sequence_step *step = &b->sequence.steps[b->step_index];
    b->started = now;
    if (step->kind != SC_STEP_WAIT) {
        b->x = step->x / 10000.f;
        b->y = step->y / 10000.f;
        b->pressed = true;
        send_touch(controller,size,SC_POINTER_ID_KEYMAP_BTN_BASE-i,
                   AMOTION_EVENT_ACTION_DOWN,b->x,b->y);
    }
    b->due = now + (step->kind == SC_STEP_SWIPE ? MIN(12,step->ms) : step->ms);
}

static void
advance_step(struct sc_keymap_button *b, size_t i, struct sc_controller *controller,
             struct sc_size size, uint64_t now) {
    const struct sc_sequence_step *step = &b->sequence.steps[b->step_index];
    if (step->kind == SC_STEP_SWIPE) {
        float t = MIN(1.f,(now-b->started)/(float)step->ms);
        b->x = (step->x + (step->end_x-step->x)*t)/10000.f;
        b->y = (step->y + (step->end_y-step->y)*t)/10000.f;
        button_touch(b,i,controller,size,AMOTION_EVENT_ACTION_MOVE);
        if (now < b->started + step->ms) {
            b->due = MIN(now+12,b->started+step->ms);
            return;
        }
    }
    if (b->pressed) button_touch(b,i,controller,size,AMOTION_EVENT_ACTION_UP);
    if (++b->step_index == b->sequence.count) {
        if (!--b->remaining) return;
        b->step_index = 0;
    }
    start_step(b,i,controller,size,now);
}

static void
open_sequence(struct sc_keymap *km, bool fresh) {
    select_timing(km,km->timing_index);
    km->sequence_open = true;
    km->sequence_new = fresh;
    km->sequence_phase = -1;
}

static void
close_sequence(struct sc_keymap *km, bool cancel) {
    if (cancel && km->sequence_new) delete_button(km,km->timing_index);
    else select_timing(km,km->timing_index);
}

// The selection token guards both ends of a transfer. Incomplete messages
// never overwrite the old program. Coordinates arrive packed x | (y<<16).
static void
sequence_command(struct sc_keymap *km, int cmd, uint32_t value) {
    if (!km->edit_mode || !km->sequence_open || km->suspended ||
            km->timing_index < 0 || (size_t)km->timing_index >= km->button_count) return;
    struct sc_keymap_button *b = &km->buttons[km->timing_index];
    if (!is_sequence(b)) return;
    struct sc_sequence *seq = &km->pending_sequence;
    unsigned lo = value & 65535, hi = value >> 16;
    if (cmd == 51) {
        if (value == km->timing_token) close_sequence(km,true);
    } else if (cmd == 46) {
        seq->count = 0;
        km->sequence_phase = value == km->timing_token ? 0 : -1;
    } else if (cmd == 50) {
        unsigned loops = lo >> 8;
        if (hi == km->timing_token && km->sequence_phase == 0 && loops && loops <= 20
                && (lo & 255) == seq->count && has_touch(seq)) {
            seq->loops = loops;
            b->sequence = *seq;
            if (km->sequence_new) replace_mouse_binding(km,b->key,km->timing_index,false);
            close_sequence(km,false);
        }
    } else if (seq->count >= SC_SEQUENCE_MAX || km->sequence_phase != cmd-47) {
        km->sequence_phase = -1;
    } else {
        struct sc_sequence_step *step = &seq->steps[seq->count];
        if (cmd == 47) {
            step->x = lo; step->y = hi;
            km->sequence_phase = 1;
        } else if (cmd == 48) {
            step->end_x = lo; step->end_y = hi;
            km->sequence_phase = 2;
        } else if (valid_step(hi,lo,step->x,step->y,step->end_x,step->end_y)) {
            step->kind = hi; step->ms = lo;
            ++seq->count;
            km->sequence_phase = 0;
        } else km->sequence_phase = -1;
    }
}

static int
sequence_state(const struct sc_keymap *km, const struct sc_screen *screen,
               char *buf, size_t capacity) {
    const struct sc_keymap_button *b = &km->buttons[km->timing_index];
    const struct sc_sequence *seq = &b->sequence;
    SDL_FRect r = screen->rect;
    int n = snprintf(buf,capacity," $%u:%u:%u:%d:%d:%d:%d:%d",
        km->timing_token,(unsigned)b->action,seq->loops ? seq->loops : 1,
        (int)lroundf(r.x),(int)lroundf(r.y),(int)lroundf(r.w),(int)lroundf(r.h),
        (int)screen->orientation);
    for (unsigned i=0; i<seq->count; ++i) {
        const struct sc_sequence_step *s = &seq->steps[i];
        if (n < 0 || (size_t)n + 36 >= capacity) return 0;
        n += snprintf(buf+n,capacity-n,",%u:%u:%u:%u:%u:%u",
                      s->kind,s->ms,s->x,s->y,s->end_x,s->end_y);
    }
    return n;
}

static void
save_sequence(FILE *f, const struct sc_sequence *seq) {
    fprintf(f,"sequence=%u,%u\n",seq->count,seq->loops);
    for (unsigned i=0; i<seq->count; ++i) {
        const struct sc_sequence_step *s = &seq->steps[i];
        fprintf(f,"step=%u,%u,%u,%u,%u,%u\n",s->kind,s->ms,s->x,s->y,s->end_x,s->end_y);
    }
}

static bool
load_sequence(FILE *f, const char *header, struct sc_sequence *seq) {
    unsigned count,loops;
    char line[128], extra;
    if (sscanf(header,"sequence=%u,%u %c",&count,&loops,&extra)!=2 ||
            !count || count > SC_SEQUENCE_MAX || !loops || loops > 20) return false;
    seq->count = count;
    seq->loops = loops;
    for (unsigned i=0; i<count; ++i) {
        unsigned kind,ms,x,y,ex,ey;
        if (!fgets(line,sizeof(line),f) ||
                sscanf(line,"step=%u,%u,%u,%u,%u,%u %c",&kind,&ms,&x,&y,&ex,&ey,&extra)!=6 ||
                !valid_step(kind,ms,x,y,ex,ey)) return false;
        seq->steps[i] = (struct sc_sequence_step){kind,ms,x,y,ex,ey};
    }
    return has_touch(seq);
}
