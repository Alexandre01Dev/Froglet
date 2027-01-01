/*
 * fletllvm-webgl.h: std.webgl for a page library, included by fletllvm-dom.h (FLETLLVM_PAGE).
 *
 * The calls of a page on WebGL 2 are written argument by argument and sent to its host (FrogletDomHostFn, ops 220 to 227),
 * which checks them and answers in the same way: LilyFrame's native/lilyframe-host/src/froglet/dom/webgl.rs says how both are
 * written. What the page keeps of it is counted as any object: an array's numbers are bytes of the library's own, and a buffer,
 * a program or a context is the six numbers the host knows it by. What each function does, and the errors it gives, are
 * those of a page built for the web (Tools/FrogCliSelfHost/web/froglet-vm.js) and of LilyFrame's page runner.
 */
#ifndef FLETLLVM_WEBGL_H
#define FLETLLVM_WEBGL_H

/* An array's kind, as the host numbers the kinds of view. */
#define FLETLLVM_GL_UINT8 1
#define FLETLLVM_GL_UINT16 4
#define FLETLLVM_GL_INT32 5
#define FLETLLVM_GL_UINT32 6
#define FLETLLVM_GL_FLOAT32 7
#define FLETLLVM_GL_LONGEST 268435456
/* What names a WebGL context, among the kinds of thing. */
#define FLETLLVM_GL_CONTEXT 20

typedef struct FletLlvmGlArray {
    FrogletObject header;
    /* A String of one byte a unit that only arrays hold, written in place; two arrays of the same numbers share it. */
    FrogletValue bytes;
    int64_t kind, start, length;
} FletLlvmGlArray;

typedef struct FletLlvmGlThing {
    FrogletObject header;
    /* Its kind, its context, the context's life, its number, and two more of its own (a location's program and link). */
    int64_t numbers[6];
} FletLlvmGlThing;

/* What getActiveUniform (kind 1) and getShaderPrecisionFormat (kind 2) answer. */
typedef struct FletLlvmGlInfo {
    FrogletObject header;
    FrogletValue fields[3];
    int64_t kind;
} FletLlvmGlInfo;

static bool fletllvm_gl_things_equal(FrogletValue self, FrogletValue other, FrogletStatus *status);
static int64_t fletllvm_gl_thing_hash(FrogletValue self, FrogletStatus *status);
static FrogletValue fletllvm_gl_display(FrogletValue self, FrogletStatus *status);

static const uint16_t fletllvm_gl_array_references[1] = { (uint16_t)offsetof(FletLlvmGlArray, bytes) };
static const uint16_t fletllvm_gl_info_references[3] = { (uint16_t)offsetof(FletLlvmGlInfo, fields),
    (uint16_t)(offsetof(FletLlvmGlInfo, fields) + sizeof(FrogletValue)), (uint16_t)(offsetof(FletLlvmGlInfo, fields) + 2 * sizeof(FrogletValue)) };

static const FrogletClassDef fletllvm_gl_array_class = {
    "Float32Array", (uint16_t)sizeof(FletLlvmGlArray), 1, false, fletllvm_gl_array_references,
    NULL, NULL, fletllvm_gl_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(PAGE_ARRAY)
};
static const FrogletClassDef fletllvm_gl_thing_class = {
    "WebGL2RenderingContext", (uint16_t)sizeof(FletLlvmGlThing), 0, false, NULL,
    NULL, fletllvm_gl_things_equal, fletllvm_gl_display, 0, 0, fletllvm_gl_thing_hash, NULL, 0, FROGLET_CLASS_OF_HOST,
    FROGLET_NUMBERED(PAGE_THING)
};
static const FrogletClassDef fletllvm_gl_info_class = {
    "WebGLActiveInfo", (uint16_t)sizeof(FletLlvmGlInfo), 3, false, fletllvm_gl_info_references,
    NULL, NULL, fletllvm_gl_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(PAGE_INFO)
};

static const FrogletClassDef *fletllvm_gl_class_of(const FrogletValue *value) {
    if (value->kind != FROGLET_OBJECT)
        return NULL;
    const FrogletClassDef *klass = froglet_class_of(froglet_as_object(*value));
    return klass == &fletllvm_gl_array_class || klass == &fletllvm_gl_thing_class || klass == &fletllvm_gl_info_class ? klass : NULL;
}

static FletLlvmGlArray *fletllvm_gl_array(const FrogletValue *value) {
    return fletllvm_gl_class_of(value) == &fletllvm_gl_array_class ? (FletLlvmGlArray *)value->payload.reference : NULL;
}

static FletLlvmGlThing *fletllvm_gl_thing(const FrogletValue *value) {
    return fletllvm_gl_class_of(value) == &fletllvm_gl_thing_class ? (FletLlvmGlThing *)value->payload.reference : NULL;
}

static const char *fletllvm_gl_array_name(int64_t kind) {
    switch (kind) {
    case FLETLLVM_GL_UINT8: return "Uint8Array";
    case FLETLLVM_GL_UINT16: return "Uint16Array";
    case FLETLLVM_GL_INT32: return "Int32Array";
    case FLETLLVM_GL_UINT32: return "Uint32Array";
    default: return "Float32Array";
    }
}

/* The type of a value of this file, as the page's code names it; NULL for any other value. */
static const char *fletllvm_gl_type_name(const FrogletValue *value) {
    static const char *const things[] = { "Object", "WebGLBuffer", "WebGLTexture", "WebGLRenderbuffer", "WebGLFramebuffer", "WebGLProgram",
        "WebGLShader", "WebGLShader", "WebGLVertexArrayObject", "WebGLSampler", "WebGLQuery", "WebGLTransformFeedback", "WebGLSync" };
    static const char *const others[] = { "WebGL2RenderingContext", "WebGLUniformLocation", "WebGLExtension", "ImageBitmap" };
    const FrogletClassDef *klass = fletllvm_gl_class_of(value);
    if (klass == NULL)
        return NULL;
    if (klass == &fletllvm_gl_array_class)
        return fletllvm_gl_array_name(((const FletLlvmGlArray *)value->payload.reference)->kind);
    if (klass == &fletllvm_gl_info_class)
        return ((const FletLlvmGlInfo *)value->payload.reference)->kind == 1 ? "WebGLActiveInfo" : "WebGLShaderPrecisionFormat";
    int64_t kind = ((const FletLlvmGlThing *)value->payload.reference)->numbers[0];
    if (kind >= 0 && kind < (int64_t)(sizeof things / sizeof things[0]))
        return things[kind];
    kind -= FLETLLVM_GL_CONTEXT;
    return kind >= 0 && kind < (int64_t)(sizeof others / sizeof others[0]) ? others[kind] : "Object";
}

static FrogletValue fletllvm_gl_display(FrogletValue self, FrogletStatus *status) {
    char shown[64];
    snprintf(shown, sizeof shown, "<%s>", fletllvm_gl_type_name(&self));
    return froglet_text_from_cstr(shown, status);
}

/* The same buffer asked for twice is one value, as the browser's object is. */
static bool fletllvm_gl_things_equal(FrogletValue self, FrogletValue other, FrogletStatus *status) {
    const FletLlvmGlThing *left = fletllvm_gl_thing(&self), *right = fletllvm_gl_thing(&other);
    (void)status;
    return left != NULL && right != NULL && memcmp(left->numbers, right->numbers, sizeof left->numbers) == 0;
}

static int64_t fletllvm_gl_thing_hash(FrogletValue self, FrogletStatus *status) {
    const FletLlvmGlThing *thing = (const FletLlvmGlThing *)self.payload.reference;
    uint64_t hash = 0;
    (void)status;
    for (int i = 0; i < 6; i++)
        hash = (hash ^ (uint64_t)thing->numbers[i]) * UINT64_C(0x9E3779B97F4A7C15);
    return (int64_t)(hash ^ (hash >> 29));
}

static void fletllvm_gl_begin(void) {
#if defined(FROGLET_SHORT_CELLS)
    froglet_definitions[FROGLET_NUMBER_PAGE_ARRAY] = &fletllvm_gl_array_class;
    froglet_definitions[FROGLET_NUMBER_PAGE_THING] = &fletllvm_gl_thing_class;
    froglet_definitions[FROGLET_NUMBER_PAGE_INFO] = &fletllvm_gl_info_class;
#endif
}

/* ── Arrays ── */

static int64_t fletllvm_gl_width(int64_t kind) {
    return kind == FLETLLVM_GL_UINT8 ? 1 : kind == FLETLLVM_GL_UINT16 ? 2 : 4;
}

static uint8_t *fletllvm_gl_data(const FletLlvmGlArray *array) {
    return froglet_text_bytes(froglet_as_text(array->bytes)) + array->start;
}

/* As a browser puts a number in an array: whole numbers wrap around, what is not a number is 0. */
static inline void fletllvm_gl_store(uint8_t *to, int64_t kind, double v) {
    if (kind == FLETLLVM_GL_FLOAT32) {
        float f = (float)v;
        memcpy(to, &f, 4);
        return;
    }
    uint32_t whole = 0;
    if (v >= -9007199254740992.0 && v <= 9007199254740992.0)
        whole = (uint32_t)(uint64_t)(int64_t)v;
    else if (v - v == 0)
        whole = (uint32_t)(int64_t)fmod(trunc(v), 4294967296.0);
    if (kind == FLETLLVM_GL_UINT8)
        *to = (uint8_t)whole;
    else if (kind == FLETLLVM_GL_UINT16) {
        uint16_t half = (uint16_t)whole;
        memcpy(to, &half, 2);
    } else
        memcpy(to, &whole, 4);
}

static inline double fletllvm_gl_load(const uint8_t *from, int64_t kind) {
    if (kind == FLETLLVM_GL_UINT8)
        return *from;
    if (kind == FLETLLVM_GL_UINT16) {
        uint16_t v;
        memcpy(&v, from, 2);
        return v;
    }
    if (kind == FLETLLVM_GL_FLOAT32) {
        float v;
        memcpy(&v, from, 4);
        return v;
    }
    uint32_t v;
    memcpy(&v, from, 4);
    return kind == FLETLLVM_GL_INT32 ? (double)(int32_t)v : (double)v;
}

static bool fletllvm_gl_number(FrogletValue value, double *out, FrogletStatus *status) {
    if (value.kind == FROGLET_INTEGER)
        *out = (double)froglet_as_i64(value);
    else if (value.kind == FROGLET_FLOAT)
        *out = froglet_as_f64(value);
    else if (value.kind == FROGLET_BOOL)
        *out = froglet_as_bool(value) ? 1 : 0;
    else {
        froglet_fail(status, "FLET3002", "An array holds numbers.");
        return false;
    }
    return true;
}

/* An array over `bytes`, which it takes. */
static FrogletValue fletllvm_gl_array_over(int64_t kind, FrogletValue bytes, int64_t start, int64_t length, FrogletStatus *status) {
    fletllvm_gl_begin();
    FrogletValue value = froglet_object_new(&fletllvm_gl_array_class, status);
    if (froglet_failed(status)) {
        froglet_release(&bytes);
        return froglet_null();
    }
    FletLlvmGlArray *array = (FletLlvmGlArray *)value.payload.reference;
    array->bytes = bytes;
    array->kind = kind;
    array->start = start;
    array->length = length;
    return value;
}

static FrogletValue fletllvm_gl_array_new(int64_t kind, int64_t length, FrogletStatus *status) {
    if (length < 0 || length > FLETLLVM_GL_LONGEST) {
        fletllvm_fail_saying(status, "FLET3002", "%s takes a length from 0 to 268435456, a List or another array.", fletllvm_gl_array_name(kind));
        return froglet_null();
    }
    /* (One byte more: a String of none is the one all empty ones are.) */
    int64_t size = length * fletllvm_gl_width(kind);
    FrogletString *text = froglet_text_allocate(size + 1, 0, status);
    if (text == NULL)
        return froglet_null();
    memset(froglet_text_bytes(text), 0, (size_t)size + 1);
    text->length = size;
    return fletllvm_gl_array_over(kind, froglet_from_text(text), 0, length, status);
}

/* The numbers of `list` put in `array` from its place `at`, where there is room for them. */
static void fletllvm_gl_put_list(FletLlvmGlArray *array, int64_t at, const FrogletValue *source, FrogletStatus *status) {
    const FrogletList *list = froglet_as_list(*source);
    const int64_t width = fletllvm_gl_width(array->kind), count = list->count;
    uint8_t *to = fletllvm_gl_data(array) + at * width;
    if (list->definition->element_kind == FROGLET_SLOT_FLOAT64 && !list->definition->holds_references && list->definition->element_size == sizeof(double)) {
        const double *items = (const double *)list->items;
        for (int64_t i = 0; i < count; i++)
            fletllvm_gl_store(to + i * width, array->kind, items[i]);
        return;
    }
    for (int64_t i = 0; i < count; i++) {
        double v = 0;
        FrogletValue index = froglet_from_i64(i), item = froglet_null();
        fletllvm_list_get(source, &index, &item, status);
        bool ok = !froglet_failed(status) && fletllvm_gl_number(item, &v, status);
        froglet_release(&item);
        if (!ok)
            return;
        fletllvm_gl_store(to + i * width, array->kind, v);
    }
}

/* `count` numbers of `source` put in `array` from its place `at`, where there is room for them. */
static void fletllvm_gl_copy(FletLlvmGlArray *array, int64_t at, const FletLlvmGlArray *source, int64_t count, FrogletStatus *status) {
    const int64_t width = fletllvm_gl_width(array->kind), narrow = fletllvm_gl_width(source->kind);
    uint8_t *to = fletllvm_gl_data(array) + at * width, *own = NULL;
    const uint8_t *from = fletllvm_gl_data(source);
    if (array->kind == source->kind || (width == narrow && array->kind != FLETLLVM_GL_FLOAT32 && source->kind != FLETLLVM_GL_FLOAT32)) {
        memmove(to, from, (size_t)(count * width));
        return;
    }
    if (array->bytes.payload.reference == source->bytes.payload.reference) { /* the same bytes under two kinds */
        own = (uint8_t *)malloc((size_t)(count * narrow) + 1);
        if (own == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "An array could not be copied.");
            return;
        }
        from = (const uint8_t *)memcpy(own, from, (size_t)(count * narrow));
    }
    for (int64_t i = 0; i < count; i++)
        fletllvm_gl_store(to + i * width, array->kind, fletllvm_gl_load(from + i * narrow, source->kind));
    free(own);
}

static FrogletValue fletllvm_gl_array_from(int64_t kind, const FrogletValue *source, FrogletStatus *status) {
    const FletLlvmGlArray *other = fletllvm_gl_array(source);
    int64_t length = source->kind == FROGLET_LIST ? froglet_as_list(*source)->count : other != NULL ? other->length
        : source->kind == FROGLET_INTEGER ? froglet_as_i64(*source) : -1;
    FrogletValue made = fletllvm_gl_array_new(kind, length, status);
    if (froglet_failed(status))
        return froglet_null();
    if (source->kind == FROGLET_LIST)
        fletllvm_gl_put_list(fletllvm_gl_array(&made), 0, source, status);
    else if (other != NULL)
        fletllvm_gl_copy(fletllvm_gl_array(&made), 0, other, length, status);
    if (froglet_failed(status))
        froglet_release(&made);
    return froglet_failed(status) ? froglet_null() : made;
}

/* A place counted from an array's start, or from its end when it is below 0, kept within it. */
static bool fletllvm_gl_place(const FletLlvmGlArray *array, const FrogletValue *args, int32_t argc, int32_t index, int64_t unsaid, int64_t *out,
        FrogletStatus *status) {
    *out = unsaid;
    if (index >= argc || args[index].kind == FROGLET_NULL)
        return true;
    if (args[index].kind != FROGLET_INTEGER)
        return fletllvm_page_wrong(status);
    int64_t place = froglet_as_i64(args[index]);
    if (place < 0)
        place = place < -array->length ? 0 : place + array->length;
    *out = place > array->length ? array->length : place;
    return true;
}

/* A member of an array; false for a name that is none of its. `argc` is -1 for a property. */
static bool fletllvm_gl_array_member(const FrogletValue *self, const char *name, const FrogletValue *args, int32_t argc, FrogletValue *out,
        FrogletStatus *status) {
    FletLlvmGlArray *array = (FletLlvmGlArray *)self->payload.reference;
    const int64_t width = fletllvm_gl_width(array->kind);
    int64_t from = 0, to = 0;
    double v = 0;
    if (argc <= 0 && strcmp(name, "length") == 0) {
        froglet_move(out, froglet_from_i64(array->length));
        return true;
    }
    if (argc < 0)
        return false;
    bool get = argc == 1 && strcmp(name, "get") == 0, set = argc == 2 && strcmp(name, "set") == 0;
    if (get || set) {
        if (args[0].kind != FROGLET_INTEGER) {
            fletllvm_page_wrong(status);
            return true;
        }
        int64_t index = froglet_as_i64(args[0]);
        if (index < 0 || index >= array->length)
            froglet_fail(status, "FLET2501", "The index is outside the array.");
        else if (set) {
            if (fletllvm_gl_number(args[1], &v, status))
                fletllvm_gl_store(fletllvm_gl_data(array) + index * width, array->kind, v);
            froglet_move(out, froglet_null());
        } else {
            v = fletllvm_gl_load(fletllvm_gl_data(array) + index * width, array->kind);
            froglet_move(out, array->kind == FLETLLVM_GL_FLOAT32 ? froglet_from_f64(v) : froglet_from_i64((int64_t)v));
        }
        return true;
    }
    if (argc >= 1 && argc <= 2 && strcmp(name, "setAll") == 0) {
        const FletLlvmGlArray *other = fletllvm_gl_array(&args[0]);
        int64_t count = args[0].kind == FROGLET_LIST ? froglet_as_list(args[0])->count : other != NULL ? other->length : -1;
        int64_t at = argc > 1 && args[1].kind == FROGLET_INTEGER ? froglet_as_i64(args[1]) : 0;
        if (count < 0)
            froglet_fail(status, "FLET3002", "setAll takes a List or another array.");
        else if (at < 0 || at > array->length || count > array->length - at)
            fletllvm_fail_saying(status, "FLET2501", "%lld values from %lld do not fit in an array of %lld.", (long long)count, (long long)at,
                (long long)array->length);
        else if (other != NULL)
            fletllvm_gl_copy(array, at, other, count, status);
        else
            fletllvm_gl_put_list(array, at, &args[0], status);
        froglet_move(out, froglet_null());
        return true;
    }
    if (argc >= 1 && argc <= 3 && strcmp(name, "fill") == 0) {
        if (fletllvm_gl_number(args[0], &v, status) && fletllvm_gl_place(array, args, argc, 1, 0, &from, status) &&
                fletllvm_gl_place(array, args, argc, 2, array->length, &to, status)) {
            uint8_t *data = fletllvm_gl_data(array);
            for (int64_t i = from; i < to; i++)
                fletllvm_gl_store(data + i * width, array->kind, v);
        }
        froglet_move(out, froglet_null());
        return true;
    }
    if (argc >= 1 && argc <= 2 && strcmp(name, "part") == 0) {
        if (fletllvm_gl_place(array, args, argc, 0, 0, &from, status) && fletllvm_gl_place(array, args, argc, 1, array->length, &to, status))
            froglet_move(out, fletllvm_gl_array_over(array->kind, froglet_retain(array->bytes), array->start + from * width, to > from ? to - from : 0, status));
        return true;
    }
    if (argc == 0 && strcmp(name, "asInts") == 0 && array->kind == FLETLLVM_GL_FLOAT32) {
        froglet_move(out, fletllvm_gl_array_over(FLETLLVM_GL_INT32, froglet_retain(array->bytes), array->start, array->length, status));
        return true;
    }
    return false;
}

/* ── Matrices: 16 numbers a column after the other, the formulas and their order froglet-vm.js's ── */

static float *fletllvm_gl_floats(const FrogletValue *value, int64_t count, FrogletStatus *status) {
    const FletLlvmGlArray *array = fletllvm_gl_array(value);
    if (array != NULL && array->kind == FLETLLVM_GL_FLOAT32 && (count == 16 ? array->length == 16 : array->length >= count))
        return (float *)(void *)fletllvm_gl_data(array);
    froglet_fail(status, "FLET3002", count == 16 ? "A matrix is a Float32Array of 16 numbers."
        : "A sight is a Float32Array of 27 numbers: six sides of four, then the eye.");
    return NULL;
}

static void fletllvm_gl_matrix(float *to, const double *from) {
    float narrow[16];
    for (int i = 0; i < 16; i++)
        narrow[i] = (float)from[i];
    memcpy(to, narrow, sizeof narrow);
}

static void fletllvm_gl_product(double *t, const float *a, const float *b) {
    for (int c = 0; c < 16; c += 4)
        for (int r = 0; r < 4; r++)
            t[c + r] = (double)a[r] * b[c] + (double)a[4 + r] * b[c + 1] + (double)a[8 + r] * b[c + 2] + (double)a[12 + r] * b[c + 3];
}

static bool fletllvm_gl_inverse(double *t, const float *n) {
    double m[16];
    for (int i = 0; i < 16; i++)
        m[i] = n[i];
#define P(x, y, z, w) (m[x] * m[y] - m[z] * m[w])
    double a = P(0, 5, 1, 4), b = P(0, 6, 2, 4), c = P(0, 7, 3, 4), d = P(1, 6, 2, 5), e = P(1, 7, 3, 5), f = P(2, 7, 3, 6);
    double g = P(8, 13, 9, 12), h = P(8, 14, 10, 12), i = P(8, 15, 11, 12), j = P(9, 14, 10, 13), k = P(9, 15, 11, 13), l = P(10, 15, 11, 14);
#undef P
    double q = a * l - b * k + c * j + d * i - e * h + f * g;
    if (q == 0 || q - q != 0)
        return false;
    t[0] = m[5] * l - m[6] * k + m[7] * j;
    t[1] = m[2] * k - m[1] * l - m[3] * j;
    t[2] = m[13] * f - m[14] * e + m[15] * d;
    t[3] = m[10] * e - m[9] * f - m[11] * d;
    t[4] = m[6] * i - m[4] * l - m[7] * h;
    t[5] = m[0] * l - m[2] * i + m[3] * h;
    t[6] = m[14] * c - m[12] * f - m[15] * b;
    t[7] = m[8] * f - m[10] * c + m[11] * b;
    t[8] = m[4] * k - m[5] * i + m[7] * g;
    t[9] = m[1] * i - m[0] * k - m[3] * g;
    t[10] = m[12] * e - m[13] * c + m[15] * a;
    t[11] = m[9] * c - m[8] * e - m[11] * a;
    t[12] = m[5] * h - m[4] * j - m[6] * g;
    t[13] = m[0] * j - m[1] * h + m[2] * g;
    t[14] = m[13] * b - m[12] * d - m[14] * a;
    t[15] = m[8] * d - m[9] * b + m[10] * a;
    for (int at = 0; at < 16; at++)
        t[at] /= q;
    return true;
}

/* A thing's place: where it stands, its turns around x, y and z, its size. */
static void fletllvm_gl_stand(double *o, const double *v) {
    double A = cos(v[3]), B = sin(v[3]), C = cos(v[4]), D = sin(v[4]), E = cos(v[5]), F = sin(v[5]);
    o[0] = C * E * v[6];
    o[1] = C * F * v[6];
    o[2] = -D * v[6];
    o[3] = 0;
    o[4] = (B * D * E - A * F) * v[7];
    o[5] = (B * D * F + A * E) * v[7];
    o[6] = B * C * v[7];
    o[7] = 0;
    o[8] = (A * D * E + B * F) * v[8];
    o[9] = (A * D * F - B * E) * v[8];
    o[10] = A * C * v[8];
    o[11] = 0;
    o[12] = v[0];
    o[13] = v[1];
    o[14] = v[2];
    o[15] = 1;
}

/* -1 when the ball (x, y, z, radius) is out of the sight's six sides, else how far (squared) its middle is from the eye. */
static double fletllvm_gl_reach(const float *m, const float *s, const double *v) {
    double x = v[0], y = v[1], z = v[2];
    double X = m[0] * x + m[4] * y + m[8] * z + m[12], Y = m[1] * x + m[5] * y + m[9] * z + m[13], Z = m[2] * x + m[6] * y + m[10] * z + m[14];
    double widest = 0;
    for (int c = 0; c < 12; c += 4) {
        double q = (double)m[c] * m[c] + (double)m[c + 1] * m[c + 1] + (double)m[c + 2] * m[c + 2];
        widest = q > widest ? q : widest;
    }
    double k = -v[3] * sqrt(widest);
    for (int i = 0; i < 24; i += 4)
        if (s[i] * X + s[i + 1] * Y + s[i + 2] * Z + s[i + 3] < k)
            return -1;
    return (X - s[24]) * (X - s[24]) + (Y - s[25]) * (Y - s[25]) + (Z - s[26]) * (Z - s[26]);
}

/* ── A call written, and its answer read ── */

static uint8_t *fletllvm_gl_call;
static size_t fletllvm_gl_length, fletllvm_gl_capacity;
/* The array the call sends (its bytes are the call's second text), and may be answered into. */
static FletLlvmGlArray *fletllvm_gl_sent;
/* The host's until it is asked again. */
static const uint8_t *fletllvm_gl_answer, *fletllvm_gl_answer_end;

static bool fletllvm_gl_put(const void *data, size_t length, FrogletStatus *status) {
    if (length > fletllvm_gl_capacity - fletllvm_gl_length) {
        size_t wanted = fletllvm_gl_capacity < 256 ? 256 : fletllvm_gl_capacity;
        while (wanted - fletllvm_gl_length < length && wanted <= ((size_t)1 << 30))
            wanted *= 2;
        uint8_t *grown = wanted - fletllvm_gl_length < length ? NULL : (uint8_t *)realloc(fletllvm_gl_call, wanted);
        if (grown == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A WebGL call could not be written.");
            return false;
        }
        fletllvm_gl_call = grown;
        fletllvm_gl_capacity = wanted;
    }
    memcpy(fletllvm_gl_call + fletllvm_gl_length, data, length);
    fletllvm_gl_length += length;
    return true;
}

static bool fletllvm_gl_put_u8(uint8_t v, FrogletStatus *status) { return fletllvm_gl_put(&v, 1, status); }
static bool fletllvm_gl_put_u32(int64_t v, FrogletStatus *status) {
    uint32_t word = v < 0 || v > UINT32_MAX ? UINT32_MAX : (uint32_t)v;
    return fletllvm_gl_put(&word, 4, status);
}

static bool fletllvm_gl_put_text(FrogletValue text, FrogletStatus *status) {
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(text, &length);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A page call's text could not be allocated.");
        return false;
    }
    bool ok = fletllvm_gl_put_u8(4, status) && fletllvm_gl_put_u32((int64_t)length, status) && fletllvm_gl_put(utf8, length, status);
    free(utf8);
    return ok;
}

/* An argument; `whole`: a list, a map or an array may be one, which holds none itself. */
static bool fletllvm_gl_put_value(const FrogletValue *value, bool whole, FrogletStatus *status) {
    switch (value->kind) {
    case FROGLET_NULL: return fletllvm_gl_put_u8(0, status);
    case FROGLET_BOOL: return fletllvm_gl_put_u8(1, status) && fletllvm_gl_put_u8(froglet_as_bool(*value) ? 1 : 0, status);
    case FROGLET_INTEGER: {
        int64_t v = froglet_as_i64(*value);
        return fletllvm_gl_put_u8(2, status) && fletllvm_gl_put(&v, 8, status);
    }
    case FROGLET_FLOAT: {
        double v = froglet_as_f64(*value);
        return fletllvm_gl_put_u8(3, status) && fletllvm_gl_put(&v, 8, status);
    }
    case FROGLET_STRING: return fletllvm_gl_put_text(*value, status);
    case FROGLET_LIST: {
        int64_t count = froglet_as_list(*value)->count;
        if (!whole)
            return fletllvm_page_wrong(status);
        bool ok = fletllvm_gl_put_u8(6, status) && fletllvm_gl_put_u32(count, status);
        for (int64_t i = 0; ok && i < count; i++) {
            FrogletValue index = froglet_from_i64(i), item = froglet_null();
            fletllvm_list_get(value, &index, &item, status);
            ok = !froglet_failed(status) && fletllvm_gl_put_value(&item, false, status);
            froglet_release(&item);
        }
        return ok;
    }
    case FROGLET_MAP: { /* its names and values, one after the other */
        const FrogletMap *map = (const FrogletMap *)value->payload.reference;
        if (!whole || map->definition->key_kind == FROGLET_INTEGER)
            return fletllvm_page_wrong(status);
        bool ok = fletllvm_gl_put_u8(6, status) && fletllvm_gl_put_u32(map->count * 2, status);
        for (int64_t slot = 0; ok && slot < map->used; slot++) {
            if (!froglet_map_alive(map, map->definition, slot))
                continue;
            FrogletValue key = froglet_map_key_value(map, slot), item = froglet_null();
            if (key.kind != FROGLET_STRING)
                return fletllvm_page_wrong(status);
            fletllvm_get_index(value, &key, &item, status);
            ok = !froglet_failed(status) && fletllvm_gl_put_text(key, status) && fletllvm_gl_put_value(&item, false, status);
            froglet_release(&item);
        }
        return ok;
    }
    case FROGLET_OBJECT: {
        FletLlvmGlThing *thing = fletllvm_gl_thing(value);
        FletLlvmGlArray *array = whole ? fletllvm_gl_array(value) : NULL;
        if (thing != NULL) {
            bool ok = fletllvm_gl_put_u8(5, status) && fletllvm_gl_put_u8((uint8_t)thing->numbers[0], status);
            for (int i = 1; ok && i < 6; i++)
                ok = fletllvm_gl_put_u32(thing->numbers[i], status);
            return ok;
        }
        if (array == NULL)
            break;
        fletllvm_gl_sent = array;
        return fletllvm_gl_put_u8(7, status) && fletllvm_gl_put_u8((uint8_t)array->kind, status) &&
            fletllvm_gl_put_u32(array->length * fletllvm_gl_width(array->kind), status);
    }
    case FROGLET_HANDLE: {
        int64_t node = 0;
        if (!froglet_dom_node(*value, 2, &node, status))
            return false;
        return fletllvm_gl_put_u8(8, status) && fletllvm_gl_put(&node, 8, status);
    }
    default: break;
    }
    froglet_fail(status, "FLET2005", "A WebGL call was given a value of another type.");
    return false;
}

/* The host asked: the operation `op`, its texts, a node and three numbers. What it answers is read by fletllvm_gl_read. */
static bool fletllvm_gl_ask(uint32_t op, const void *text, size_t length, const void *text2, size_t length2, int64_t node, int64_t other,
        int64_t number, int64_t *value, FrogletStatus *status) {
    FrogletDomCall call;
    FrogletDomResult result;
    memset(&call, 0, sizeof call);
    call.op = op;
    call.node = node;
    call.other = other;
    call.number = number;
    call.text = (const char *)text;
    call.text_length = length;
    call.text2 = (const char *)text2;
    call.text2_length = length2;
    fletllvm_gl_answer = fletllvm_gl_answer_end = NULL;
    if (!froglet_dom_invoke(&call, &result, status))
        return false;
    if (result.has_text) {
        fletllvm_gl_answer = (const uint8_t *)result.text;
        fletllvm_gl_answer_end = fletllvm_gl_answer + result.text_length;
    }
    if (value != NULL)
        *value = result.value;
    return true;
}

static bool fletllvm_gl_take(void *to, size_t length) {
    if ((size_t)(fletllvm_gl_answer_end - fletllvm_gl_answer) < length)
        return false;
    memcpy(to, fletllvm_gl_answer, length);
    fletllvm_gl_answer += length;
    return true;
}

static FrogletValue fletllvm_gl_unread(FrogletStatus *status) {
    if (!froglet_failed(status))
        froglet_fail(status, "FLET3305", "The page's answer cannot be read.");
    return froglet_null();
}

/* The bytes of a text or of an array: how many, then where they are. */
static const uint8_t *fletllvm_gl_take_bytes(uint32_t *length) {
    if (!fletllvm_gl_take(length, 4) || (size_t)(fletllvm_gl_answer_end - fletllvm_gl_answer) < *length)
        return NULL;
    const uint8_t *bytes = fletllvm_gl_answer;
    fletllvm_gl_answer += *length;
    return bytes;
}

/* The next value of the answer. `depth`: a list holds values, and its values may be lists, a few deep at most. */
static FrogletValue fletllvm_gl_read(int depth, FrogletStatus *status) {
    uint8_t tag = 0, small = 0;
    uint32_t words[5];
    if (!fletllvm_gl_take(&tag, 1))
        return fletllvm_gl_unread(status);
    switch (tag) {
    case 0:
    case 1: return froglet_null();
    case 2: return fletllvm_gl_take(&small, 1) ? froglet_from_bool(small != 0) : fletllvm_gl_unread(status);
    case 3: {
        double v = 0;
        if (!fletllvm_gl_take(&v, 8))
            return fletllvm_gl_unread(status);
        if (v >= -9007199254740992.0 && v <= 9007199254740992.0 && v == (double)(int64_t)v)
            return froglet_from_i64((int64_t)v);
        return froglet_from_f64(v);
    }
    case 4: {
        FrogletValue out = froglet_null();
        const uint8_t *bytes = fletllvm_gl_take_bytes(words);
        if (bytes == NULL)
            return fletllvm_gl_unread(status);
        if (froglet_lib_text_from_utf8(words[0] > 0 ? (const char *)bytes : "", words[0], &out, status) == 0)
            return out;
        if (status->code == NULL)
            froglet_fail(status, "FLET3305", "The page answered text that is not UTF-8.");
        return froglet_null();
    }
    case 5: {
        if (!fletllvm_gl_take(&small, 1) || !fletllvm_gl_take(words, sizeof words))
            return fletllvm_gl_unread(status);
        fletllvm_gl_begin();
        FrogletValue made = froglet_object_new(&fletllvm_gl_thing_class, status);
        if (froglet_failed(status))
            return froglet_null();
        FletLlvmGlThing *thing = (FletLlvmGlThing *)made.payload.reference;
        thing->numbers[0] = small;
        for (int i = 0; i < 5; i++)
            thing->numbers[i + 1] = words[i];
        return made;
    }
    case 6: {
        if (depth > 4 || !fletllvm_gl_take(words, 4) || (size_t)(fletllvm_gl_answer_end - fletllvm_gl_answer) < words[0])
            return fletllvm_gl_unread(status);
        FrogletValue list = froglet_list_new(&fletllvm_any_list_def, words[0], status);
        for (uint32_t i = 0; !froglet_failed(status) && i < words[0]; i++) {
            FrogletValue item = fletllvm_gl_read(depth + 1, status);
            if (froglet_failed(status))
                break;
            ((FrogletValue *)froglet_as_list(list)->items)[i] = item;
            froglet_as_list(list)->count = (int64_t)i + 1;
        }
        if (froglet_failed(status))
            froglet_release(&list);
        return froglet_failed(status) ? froglet_null() : list;
    }
    case 7: {
        const uint8_t *bytes = fletllvm_gl_take(&small, 1) ? fletllvm_gl_take_bytes(words) : NULL;
        if (bytes == NULL)
            return fletllvm_gl_unread(status);
        FrogletValue array = fletllvm_gl_array_new(small, words[0] / fletllvm_gl_width(small), status);
        if (!froglet_failed(status))
            memcpy(fletllvm_gl_data(fletllvm_gl_array(&array)), bytes, (size_t)(words[0] / fletllvm_gl_width(small) * fletllvm_gl_width(small)));
        return array;
    }
    case 8: {
        int64_t node = 0;
        return fletllvm_gl_take(&node, 8) ? froglet_dom_handle(node, 2) : fletllvm_gl_unread(status);
    }
    case 9: {
        if (!fletllvm_gl_take(&small, 1))
            return fletllvm_gl_unread(status);
        FrogletValue fields = fletllvm_gl_read(depth + 1, status);
        if (froglet_failed(status) || fields.kind != FROGLET_LIST) {
            froglet_release(&fields);
            return fletllvm_gl_unread(status);
        }
        fletllvm_gl_begin();
        FrogletValue made = froglet_object_new(&fletllvm_gl_info_class, status);
        if (!froglet_failed(status)) {
            FletLlvmGlInfo *info = (FletLlvmGlInfo *)made.payload.reference;
            info->kind = small;
            for (int64_t i = 0; i < 3 && i < froglet_as_list(fields)->count; i++)
                info->fields[i] = froglet_retain(((const FrogletValue *)froglet_as_list(fields)->items)[i]);
        }
        froglet_release(&fields);
        return made;
    }
    default: return fletllvm_gl_unread(status);
    }
}

/* A method of the browser's, by its number, called on a context (0: none), and what it answers. */
static FrogletValue fletllvm_gl_send(int64_t context, int64_t method, const FrogletValue *args, int32_t argc, FrogletStatus *status) {
    fletllvm_gl_length = 0;
    fletllvm_gl_sent = NULL;
    bool ok = fletllvm_gl_put_u32(context, status) && fletllvm_gl_put_u32(method, status);
    for (int32_t i = 0; ok && i < argc; i++)
        ok = fletllvm_gl_put_value(&args[i], true, status);
    FletLlvmGlArray *sent = fletllvm_gl_sent;
    size_t size = sent != NULL ? (size_t)(sent->length * fletllvm_gl_width(sent->kind)) : 0;
    if (!ok || !fletllvm_gl_ask(220u, fletllvm_gl_call, fletllvm_gl_length, sent != NULL ? fletllvm_gl_data(sent) : NULL, size, 0, 0, 0, NULL, status))
        return froglet_null();
    if (fletllvm_gl_answer == fletllvm_gl_answer_end)
        return froglet_null();
    if (*fletllvm_gl_answer == 10) { /* what was asked for is written in the array given */
        uint32_t length = 0;
        fletllvm_gl_answer++;
        const uint8_t *bytes = fletllvm_gl_take_bytes(&length);
        if (bytes == NULL || sent == NULL || length != size)
            return fletllvm_gl_unread(status);
        memcpy(fletllvm_gl_data(sent), bytes, size);
        return froglet_null();
    }
    return fletllvm_gl_read(0, status);
}

/* The browser's numbers of the methods called, by the address of their names: those of the program's constants. */
#define FLETLLVM_GL_METHODS 512
static struct { const char *name; int64_t number; } fletllvm_gl_methods[FLETLLVM_GL_METHODS];

static int64_t fletllvm_gl_method_number(const char *name, FrogletStatus *status) {
    size_t at = (size_t)(((uint64_t)(uintptr_t)name * UINT64_C(0x9E3779B97F4A7C15)) >> 55), length = strcspn(name, "\t");
    int64_t number = -1;
    for (int tried = 0; tried < 8; tried++, at = (at + 1) % FLETLLVM_GL_METHODS) {
        if (fletllvm_gl_methods[at].name == name)
            return fletllvm_gl_methods[at].number;
        if (fletllvm_gl_methods[at].name == NULL)
            break;
    }
    if (!fletllvm_gl_ask(221u, name, length, NULL, 0, 0, 0, 0, &number, status))
        return -1;
    fletllvm_gl_methods[at].name = name;
    fletllvm_gl_methods[at].number = number;
    return number;
}

/* A member of a value of this file: a method called with `argc` arguments, or a property (-1). */
static void fletllvm_gl_member(const FrogletValue *receiver, const char *name, const FrogletValue *args, int32_t argc, FrogletValue *out,
        FrogletStatus *status) {
    const FrogletClassDef *klass = fletllvm_gl_class_of(receiver);
    if (klass == &fletllvm_gl_array_class) {
        if (fletllvm_gl_array_member(receiver, name, args, argc, out, status))
            return;
    } else if (klass == &fletllvm_gl_info_class) {
        static const char *const names[2][3] = { { "size", "type", "name" }, { "rangeMin", "rangeMax", "precision" } };
        const FletLlvmGlInfo *info = (const FletLlvmGlInfo *)receiver->payload.reference;
        for (int i = 0; i < 3 && argc < 0; i++)
            if (strcmp(name, names[info->kind == 1 ? 0 : 1][i]) == 0) {
                froglet_assign(out, info->fields[i]);
                return;
            }
    } else {
        const FletLlvmGlThing *thing = (const FletLlvmGlThing *)receiver->payload.reference;
        if (thing->numbers[0] == FLETLLVM_GL_CONTEXT) {
            int64_t number = fletllvm_gl_method_number(name, status);
            if (froglet_failed(status))
                return;
            if (number >= 0) {
                /* (Held for the call: an array may be let go by who gave it.) */
                froglet_move(out, fletllvm_gl_send(thing->numbers[1], number, args, argc < 0 ? 0 : argc, status));
                return;
            }
        }
    }
    fletllvm_fail_saying(status, "FLET3004", "Type '%s' has no %s '%.*s'.", fletllvm_gl_type_name(receiver), argc < 0 ? "property" : "method",
        (int)strcspn(name, "\t"), name);
}

/* ── What the host calls the page back for: a frame, an element watched, a file ──
 * Their functions have numbers of their own, after those of std.dom's and of its timers (FLETLLVM_PAGE_WAKES): each is told
 * something of its own, and the same function may be a timer's too. */

#define FLETLLVM_GL_FIRST (FROGLET_DOM_MAX_LISTENERS + FLETLLVM_PAGE_WAKES)
enum { FLETLLVM_GL_FRAME = 1, FLETLLVM_GL_NEWS, FLETLLVM_GL_SEEN, FLETLLVM_GL_SIZED, FLETLLVM_GL_CHANGED };
typedef struct FletLlvmGlListener { FrogletValue function; int32_t sort; } FletLlvmGlListener;
static FletLlvmGlListener *fletllvm_gl_listeners;
static int64_t fletllvm_gl_listener_count, fletllvm_gl_listener_capacity;

/* The place of the listener the host names so, or -1. */
static int64_t fletllvm_gl_listener(int64_t listener) {
    /* (Any number may come from the host: none is taken from one that is no listener's.) */
    if (listener <= FLETLLVM_GL_FIRST || listener > FLETLLVM_GL_FIRST + fletllvm_gl_listener_count)
        return -1;
    int64_t at = listener - FLETLLVM_GL_FIRST - 1;
    return fletllvm_gl_listeners[at].sort != 0 ? at : -1;
}

static bool fletllvm_gl_forget(int64_t listener) {
    int64_t at = fletllvm_gl_listener(listener);
    if (at < 0)
        return false;
    fletllvm_gl_listeners[at].sort = 0;
    froglet_release(&fletllvm_gl_listeners[at].function);
    return true;
}

/* A function kept for the host to call; 0 when it cannot be. */
static int64_t fletllvm_gl_listen(FrogletValue function, int32_t sort, FrogletStatus *status) {
    if (function.kind != FROGLET_FUNCTION || (function.auxiliary & FROGLET_AUX_FRAME)) {
        froglet_fail(status, "FLET2028", "A callback must be a function.");
        return 0;
    }
    int64_t at = 0;
    while (at < fletllvm_gl_listener_count && fletllvm_gl_listeners[at].sort != 0)
        at++;
    if (at >= FROGLET_DOM_MAX_LISTENERS) {
        froglet_fail(status, "FLET3306", "A page script may hold 65536 listeners at most.");
        return 0;
    }
    if (at == fletllvm_gl_listener_capacity) {
        int64_t grown = at < 16 ? 16 : at * 2;
        FletLlvmGlListener *table = (FletLlvmGlListener *)froglet_mem_realloc(fletllvm_gl_listeners, (size_t)grown * sizeof *table);
        if (table == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The table of listeners could not grow.");
            return 0;
        }
        fletllvm_gl_listeners = table;
        fletllvm_gl_listener_capacity = grown;
    }
    if (at == fletllvm_gl_listener_count)
        fletllvm_gl_listener_count++;
    fletllvm_gl_listeners[at].function = froglet_retain(function);
    fletllvm_gl_listeners[at].sort = sort;
    return FLETLLVM_GL_FIRST + 1 + at;
}

/* The host asked with a function of the page's, let go when it refuses. */
static int64_t fletllvm_gl_ask_calling(uint32_t op, const void *text, size_t length, const void *text2, size_t length2, int64_t node, int64_t number,
        FrogletValue function, int32_t sort, FrogletStatus *status) {
    int64_t value = 0, listener = fletllvm_gl_listen(function, sort, status);
    if (listener != 0 && !fletllvm_gl_ask(op, text, length, text2, length2, node, listener, number, &value, status))
        fletllvm_gl_forget(listener);
    return value;
}

/* The function at `at` called with what the host tells it, as much of it as it takes. */
static void fletllvm_gl_run(FletLlvmModule *mod, int64_t at, FrogletStatus *status) {
    const int32_t sort = fletllvm_gl_listeners[at].sort;
    /* Held for the call: a listener may take itself away. */
    FrogletValue function = froglet_retain(fletllvm_gl_listeners[at].function), told = froglet_null(), returned = froglet_null();
    FrogletValue args[2] = { froglet_null(), froglet_null() };
    int32_t given = 0, wants = froglet_as_closure(function)->definition->parameter_count;
    if (fletllvm_gl_ask(sort == FLETLLVM_GL_FRAME ? 227u : 226u, NULL, 0, NULL, 0, 0, 0, 0, NULL, status) && fletllvm_gl_answer != fletllvm_gl_answer_end)
        told = fletllvm_gl_read(0, status);
    if (sort == FLETLLVM_GL_FRAME) {
        args[0] = told.kind == FROGLET_INTEGER ? froglet_from_f64((double)froglet_as_i64(told)) : froglet_retain(told);
        given = 1;
    } else if (sort == FLETLLVM_GL_NEWS || sort == FLETLLVM_GL_SEEN) {
        args[0] = froglet_retain(told);
        given = 1;
    } else if (sort == FLETLLVM_GL_SIZED && told.kind == FROGLET_LIST) {
        for (; given < 2 && given < froglet_as_list(told)->count; given++)
            args[given] = froglet_retain(((const FrogletValue *)froglet_as_list(told)->items)[given]);
    }
    if (!froglet_failed(status)) {
        if (wants > given)
            froglet_fail(status, "FLET2029", "The callback takes more arguments than the page gives.");
        else
            fletllvm_call_value(mod, &function, args, wants, &returned, status);
    }
    froglet_release(&returned);
    froglet_release(&args[0]);
    froglet_release(&args[1]);
    froglet_release(&told);
    froglet_release(&function);
}

/* ── The functions of std.webgl ── */

/* Those a page library has (NativeNames.flet says the same names), with how many arguments each takes. */
static const struct { const char *name; int8_t least, most; } fletllvm_gl_functions[] = {
    { "webgl2", 1, 2 }, { "Float32Array", 1, 1 }, { "Int32Array", 1, 1 }, { "Uint32Array", 1, 1 }, { "Uint16Array", 1, 1 }, { "Uint8Array", 1, 1 },
    { "requestAnimationFrame", 1, 1 }, { "cancelAnimationFrame", 1, 1 }, { "onScreen", 2, 2 }, { "onPixels", 2, 2 }, { "onContent", 2, 2 },
    { "loadBytes", 3, 3 }, { "imageOf", 3, 3 }, { "lessMotion", 0, 0 }, { "copyPicture", 4, 4 }, { "matrixProduct", 3, 3 },
    { "matrixInverse", 2, 2 }, { "matrixPlace", 10, 10 }, { "matrixReach", 6, 6 }
};
enum {
    FLETLLVM_GL_webgl2, FLETLLVM_GL_Float32Array, FLETLLVM_GL_Int32Array, FLETLLVM_GL_Uint32Array, FLETLLVM_GL_Uint16Array, FLETLLVM_GL_Uint8Array,
    FLETLLVM_GL_requestAnimationFrame, FLETLLVM_GL_cancelAnimationFrame, FLETLLVM_GL_onScreen, FLETLLVM_GL_onPixels, FLETLLVM_GL_onContent,
    FLETLLVM_GL_loadBytes, FLETLLVM_GL_imageOf, FLETLLVM_GL_lessMotion, FLETLLVM_GL_copyPicture, FLETLLVM_GL_matrixProduct,
    FLETLLVM_GL_matrixInverse, FLETLLVM_GL_matrixPlace, FLETLLVM_GL_matrixReach, FLETLLVM_GL_COUNT
};
_Static_assert(sizeof fletllvm_gl_functions / sizeof fletllvm_gl_functions[0] == FLETLLVM_GL_COUNT, "each function has its number");

/* The number from 0 of the function `name`, what follows "std.webgl."; -1 for none. */
static int32_t fletllvm_gl_function(const char *name) {
    for (int32_t i = 0; i < FLETLLVM_GL_COUNT; i++)
        if (strcmp(name, fletllvm_gl_functions[i].name) == 0)
            return i;
    return -1;
}

static bool fletllvm_gl_numbers(const FrogletValue *args, int32_t count, double *out, FrogletStatus *status) {
    for (int32_t i = 0; i < count; i++)
        if (!fletllvm_gl_number(args[i], out + i, status))
            return false;
    return true;
}

static FrogletValue fletllvm_gl_call_function(int32_t which, const FrogletValue *args, int32_t argc, FrogletStatus *status) {
    static const int64_t kinds[] = { FLETLLVM_GL_FLOAT32, FLETLLVM_GL_INT32, FLETLLVM_GL_UINT32, FLETLLVM_GL_UINT16, FLETLLVM_GL_UINT8 };
    const FrogletValue none = froglet_null();
    double v[9], wide[16];
    float a[16], b[27], *into, *left, *right;
    int64_t node = 0;
    if (argc < fletllvm_gl_functions[which].least || argc > fletllvm_gl_functions[which].most) {
        froglet_fail(status, "FLET2029", "A page call was given a wrong number of arguments.");
        return none;
    }
    switch (which) {
    case FLETLLVM_GL_webgl2:
    case FLETLLVM_GL_copyPicture: {
        int64_t number = fletllvm_gl_method_number(fletllvm_gl_functions[which].name, status);
        return froglet_failed(status) ? none : fletllvm_gl_send(0, number, args, argc, status);
    }
    case FLETLLVM_GL_Float32Array:
    case FLETLLVM_GL_Int32Array:
    case FLETLLVM_GL_Uint32Array:
    case FLETLLVM_GL_Uint16Array:
    case FLETLLVM_GL_Uint8Array: return fletllvm_gl_array_from(kinds[which - FLETLLVM_GL_Float32Array], &args[0], status);
    case FLETLLVM_GL_requestAnimationFrame:
        return froglet_from_i64(fletllvm_gl_ask_calling(222u, NULL, 0, NULL, 0, 0, 0, args[0], FLETLLVM_GL_FRAME, status));
    case FLETLLVM_GL_cancelAnimationFrame: { /* clearTimeout: a frame is a timer of the host's */
        FrogletDomCall call;
        FrogletDomResult result;
        memset(&call, 0, sizeof call);
        call.op = 4u;
        call.number = -1;
        if (args[0].kind != FROGLET_INTEGER) {
            fletllvm_page_wrong(status);
            return none;
        }
        call.other = froglet_as_i64(args[0]);
        froglet_dom_invoke(&call, &result, status);
        return none;
    }
    case FLETLLVM_GL_onScreen:
    case FLETLLVM_GL_onPixels:
    case FLETLLVM_GL_onContent:
        if (froglet_dom_node(args[0], 2, &node, status))
            fletllvm_gl_ask_calling(223u, NULL, 0, NULL, 0, node, which - FLETLLVM_GL_onScreen, args[1],
                FLETLLVM_GL_SEEN + which - FLETLLVM_GL_onScreen, status);
        return none;
    case FLETLLVM_GL_loadBytes: {
        size_t length = 0;
        if (args[0].kind != FROGLET_STRING || args[1].kind != FROGLET_INTEGER) {
            fletllvm_page_wrong(status);
            return none;
        }
        char *address = froglet_lib_text_to_utf8(args[0], &length);
        if (address == NULL)
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A page call's text could not be allocated.");
        else
            fletllvm_gl_ask_calling(224u, address, length, NULL, 0, 0, froglet_as_i64(args[1]), args[2], FLETLLVM_GL_NEWS, status);
        free(address);
        return none;
    }
    case FLETLLVM_GL_imageOf: {
        const FletLlvmGlArray *bytes = fletllvm_gl_array(&args[0]);
        if (bytes == NULL || bytes->kind != FLETLLVM_GL_UINT8)
            froglet_fail(status, "FLET3002", "imageOf takes the bytes of a picture, a Uint8Array.");
        else
            fletllvm_gl_ask_calling(225u, NULL, 0, fletllvm_gl_data(bytes), (size_t)bytes->length, 0, 0, args[2], FLETLLVM_GL_NEWS, status);
        return none;
    }
    /* (No host tells the system's preference yet: a page's style sheet hears it, prefers-reduced-motion.) */
    case FLETLLVM_GL_lessMotion: return froglet_from_bool(false);
    case FLETLLVM_GL_matrixProduct:
        if ((into = fletllvm_gl_floats(&args[0], 16, status)) == NULL || (left = fletllvm_gl_floats(&args[1], 16, status)) == NULL ||
                (right = fletllvm_gl_floats(&args[2], 16, status)) == NULL)
            return none;
        memcpy(a, left, sizeof a);
        memcpy(b, right, sizeof a);
        fletllvm_gl_product(wide, a, b);
        fletllvm_gl_matrix(into, wide);
        return none;
    case FLETLLVM_GL_matrixInverse:
        if ((into = fletllvm_gl_floats(&args[0], 16, status)) == NULL || (left = fletllvm_gl_floats(&args[1], 16, status)) == NULL)
            return none;
        memcpy(a, left, sizeof a);
        if (!fletllvm_gl_inverse(wide, a))
            return froglet_from_bool(false);
        fletllvm_gl_matrix(into, wide);
        return froglet_from_bool(true);
    case FLETLLVM_GL_matrixPlace:
        if ((into = fletllvm_gl_floats(&args[0], 16, status)) == NULL || !fletllvm_gl_numbers(args + 1, 9, v, status))
            return none;
        fletllvm_gl_stand(wide, v);
        fletllvm_gl_matrix(into, wide);
        return none;
    default: /* matrixReach: matrix, x, y, z, radius, sight */
        if ((left = fletllvm_gl_floats(&args[0], 16, status)) == NULL || !fletllvm_gl_numbers(args + 1, 4, v, status) ||
                (right = fletllvm_gl_floats(&args[5], 27, status)) == NULL)
            return none;
        memcpy(a, left, sizeof a);
        memcpy(b, right, sizeof b);
        return froglet_from_f64(fletllvm_gl_reach(a, b, v));
    }
}

/* What is let go when the runtime ends. */
static void fletllvm_gl_release(void) {
    for (int64_t at = 0; at < fletllvm_gl_listener_count; at++)
        froglet_release(&fletllvm_gl_listeners[at].function);
    froglet_mem_free(fletllvm_gl_listeners);
    fletllvm_gl_listeners = NULL;
    fletllvm_gl_listener_count = fletllvm_gl_listener_capacity = 0;
    free(fletllvm_gl_call);
    fletllvm_gl_call = NULL;
    fletllvm_gl_length = fletllvm_gl_capacity = 0;
    fletllvm_gl_answer = fletllvm_gl_answer_end = NULL;
    memset(fletllvm_gl_methods, 0, sizeof fletllvm_gl_methods);
}

#endif /* FLETLLVM_WEBGL_H */
