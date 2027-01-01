// The start and end stay in the legacy gesture fields. Intermediate
// samples use normalized coordinates and elapsed SDL event time.
static uint64_t
event_ms(uint64_t timestamp) {
    return timestamp ? timestamp / SDL_NS_PER_MS : SDL_GetTicks();
}

static void
append_sample(struct sc_keymap *km, float x, float y, uint16_t ms) {
    struct sc_keymap_button *b = &km->recording;
    b->end_x = x;
    b->end_y = y;
    b->timing_ms = ms;
    // Bound the cost of high-rate mice. Thin the whole trace progressively
    // so even a long drag retains its beginning and its pauses.
    unsigned n = b->sample_count;
    // Keep the live tip separate from the settled samples. Increase the
    // sampling interval after thinning, so old segments retain their detail.
    if (n && (ms <= b->samples[n-1].ms ||
            (n > 1 && b->samples[n-1].ms - b->samples[n-2].ms < km->sample_interval))) {
        --n;
    } else if (n == SC_KEYMAP_SAMPLES) {
        for (unsigned i = 0; i < n/2; ++i) b->samples[i] = b->samples[2*i+1];
        n /= 2;
        km->sample_interval *= 2;
    }
    b->samples[n] = (struct sc_keymap_sample){
        lroundf(x * 65535), lroundf(y * 65535), ms
    };
    b->sample_count = n+1;
}

static void
record_move(struct sc_keymap *km, float x, float y, uint64_t timestamp) {
    struct sc_keymap_button *b = &km->recording;
    uint64_t now = event_ms(timestamp);
    uint16_t ms = now > b->started ? MIN(now - b->started, 30000) : 1;
    // SDL sends no motion while the pointer is still. Preserve a real pause
    // instead of interpolating the next movement across the whole gap.
    if (km->recording_idle && ms > b->timing_ms + 40) {
        append_sample(km,b->end_x,b->end_y,ms-8);
    }
    km->recording_idle = false;
    append_sample(km,x,y,ms);
}

static void
swipe_position(struct sc_keymap_button *b, uint64_t elapsed) {
    unsigned duration = button_ms(b);
    float x = b->nx, y = b->ny;
    unsigned prev = 0;
    for (unsigned i = 0; i <= b->sample_count; ++i) {
        bool last = i == b->sample_count;
        unsigned next = last ? duration : b->samples[i].ms;
        float nx = last ? b->end_x : b->samples[i].x / 65535.f;
        float ny = last ? b->end_y : b->samples[i].y / 65535.f;
        if (elapsed < next || last) {
            float t = elapsed >= next ? 1.f : (float)(elapsed-prev)/(next-prev);
            b->x = x + (nx-x)*t;
            b->y = y + (ny-y)*t;
            return;
        }
        prev = next;
        x = nx;
        y = ny;
    }
}

static void
move_swipe(struct sc_keymap_button *b, float x, float y) {
    float left = MIN(b->nx,b->end_x), right = MAX(b->nx,b->end_x);
    float top = MIN(b->ny,b->end_y), bottom = MAX(b->ny,b->end_y);
    for (unsigned i = 0; i < b->sample_count; ++i) {
        float sx = b->samples[i].x / 65535.f, sy = b->samples[i].y / 65535.f;
        left = MIN(left,sx);
        right = MAX(right,sx);
        top = MIN(top,sy);
        bottom = MAX(bottom,sy);
    }
    float dx = clampf(x-b->end_x, -left, 1-right);
    float dy = clampf(y-b->end_y, -top, 1-bottom);
    for (unsigned i = 0; i < b->sample_count; ++i) {
        b->samples[i].x = lroundf(clampf(b->samples[i].x + dx*65535,0,65535));
        b->samples[i].y = lroundf(clampf(b->samples[i].y + dy*65535,0,65535));
    }
    b->nx += dx;
    b->ny += dy;
    b->end_x += dx;
    b->end_y += dy;
}
