/// @file fm_parse.c
/// @brief Pure parsers for Linux text files (PSI, cgroup v2, smaps_rollup) and for configuration numbers.
/// No system access: they are compiled and tested everywhere, and fuzzed.
#include "fm_internal.h"

#include <string.h>

static int is_digit(char c) { return c >= '0' && c <= '9'; }
static int is_space(char c) { return c == ' ' || c == '\t' || c == '\n' || c == '\r'; }

int fm_parse_decimal(const char *s, int64_t max, int64_t *out) {
    if (!s || !out) return 0;
    while (is_space(*s)) s++;
    if (!is_digit(*s)) return 0;
    int64_t v = 0;
    while (is_digit(*s)) {
        int d = *s - '0';
        if (v > (max - d) / 10) return 0;
        v = v * 10 + d;
        s++;
    }
    while (is_space(*s)) s++;
    if (*s) return 0;
    *out = v;
    return 1;
}

/* Decimal number with two digits after the point, in hundredths ("12.34" → 1234), capped at 100000. */
static int parse_x100(const char *s, int32_t *out) {
    int32_t v = 0;
    if (!is_digit(*s)) return 0;
    while (is_digit(*s)) {
        if (v > 100000) return 0;
        v = v * 10 + (*s - '0');
        s++;
    }
    v *= 100;
    if (*s == '.') {
        s++;
        if (is_digit(*s)) { v += (*s - '0') * 10; s++; }
        if (is_digit(*s)) { v += (*s - '0'); s++; }
    }
    *out = v;
    return 1;
}

/* Looks for "avg10=" on the line that starts with `kind`. */
static int psi_line(const char *text, const char *kind, int32_t *out) {
    size_t kl = strlen(kind);
    const char *l = text;
    while (l && *l) {
        if (strncmp(l, kind, kl) == 0 && l[kl] == ' ') {
            const char *e = strchr(l, '\n');
            const char *a = strstr(l, "avg10=");
            if (!a || (e && a > e)) return 0;
            return parse_x100(a + 6, out);
        }
        l = strchr(l, '\n');
        if (l) l++;
    }
    return 0;
}

int fm_parse_psi(const char *text, int32_t *some, int32_t *full) {
    if (!text || !some || !full) return 0;
    *some = *full = 0;
    int ok = psi_line(text, "some", some);
    if (!psi_line(text, "full", full)) *full = 0; /* "full" is missing on old kernels */
    return ok;
}

int fm_parse_cgroup_path(const char *text, char *out, size_t cap) {
    if (!text || !out || cap == 0) return 0;
    out[0] = 0;
    const char *l = text;
    while (l && *l) {
        if (strncmp(l, "0::", 3) == 0) {
            const char *s = l + 3;
            size_t n = 0;
            while (s[n] && s[n] != '\n') n++;
            if (n == 0 || n >= cap || s[0] != '/') return 0;
            for (size_t i = 0; i + 1 < n; i++)
                if (s[i] == '.' && s[i + 1] == '.') return 0; /* no climbing out of /sys/fs/cgroup */
            memcpy(out, s, n);
            out[n] = 0;
            return 1;
        }
        l = strchr(l, '\n');
        if (l) l++;
    }
    return 0;
}

static int key_value(const char *text, const char *key, int64_t *out) {
    size_t kl = strlen(key);
    const char *l = text;
    while (l && *l) {
        if (strncmp(l, key, kl) == 0 && l[kl] == ' ') {
            const char *s = l + kl;
            while (*s == ' ') s++;
            int64_t v = 0;
            if (!is_digit(*s)) return 0;
            while (is_digit(*s)) {
                if (v > (INT64_MAX - 9) / 10) return 0;
                v = v * 10 + (*s - '0');
                s++;
            }
            *out = v;
            return 1;
        }
        l = strchr(l, '\n');
        if (l) l++;
    }
    return 0;
}

int fm_parse_cg_events(const char *text, int64_t *high, int64_t *max, int64_t *oom_kill) {
    if (!text || !high || !max || !oom_kill) return 0;
    *high = *max = *oom_kill = 0;
    int ok = key_value(text, "high", high);
    ok &= key_value(text, "max", max);
    if (!key_value(text, "oom_kill", oom_kill)) *oom_kill = 0;
    return ok;
}

int fm_parse_i64_or_max(const char *text, int64_t *out) {
    if (!text || !out) return 0;
    while (is_space(*text)) text++;
    if (strncmp(text, "max", 3) == 0) {
        const char *s = text + 3;
        while (is_space(*s)) s++;
        if (*s) return 0;
        *out = -1;
        return 1;
    }
    return fm_parse_decimal(text, INT64_MAX, out);
}

int fm_parse_kb_field(const char *text, const char *key, int64_t *out_bytes) {
    if (!text || !key || !out_bytes) return 0;
    size_t kl = strlen(key);
    const char *l = text;
    while (l && *l) {
        if (strncmp(l, key, kl) == 0) {
            const char *s = l + kl;
            while (*s == ' ' || *s == '\t') s++;
            int64_t v = 0;
            if (!is_digit(*s)) return 0;
            while (is_digit(*s)) {
                if (v > (INT64_MAX / 1024 - 9) / 10) return 0;
                v = v * 10 + (*s - '0');
                s++;
            }
            *out_bytes = v * 1024;
            return 1;
        }
        l = strchr(l, '\n');
        if (l) l++;
    }
    return 0;
}

/* Defaults of fm_pressure_config (DESIGN.md, "Pressure"). */
static const fm_pressure_config fm_pressure_default = {
    sizeof(fm_pressure_config), 5000u, 10, 25, 50, 1000, 500, 2000, 90, 95};

/* One field: 0 = default, FM_PRESSURE_OFF = off, otherwise 1..max. */
static int pressure_field(int32_t in, int32_t def, int32_t max, int32_t *out) {
    if (in == 0) {
        *out = def;
        return 1;
    }
    if (in == FM_PRESSURE_OFF || (in >= 1 && in <= max)) {
        *out = in;
        return 1;
    }
    return 0;
}

int32_t fm_pressure_resolve(const fm_pressure_config *in, fm_pressure_config *out) {
    const fm_pressure_config *d = &fm_pressure_default;
    if (!in) {
        *out = *d;
        return FM_OK;
    }
    if (in->size < FM_PRESSURE_V1_SIZE) return FM_E_INVAL;
    fm_pressure_config r;
    r.size = (uint32_t)sizeof r;
    r.refire_ms = in->refire_ms ? in->refire_ms : d->refire_ms;
    int ok = pressure_field(in->release_low_pct, d->release_low_pct, 100, &r.release_low_pct) &&
             pressure_field(in->release_moderate_pct, d->release_moderate_pct, 100, &r.release_moderate_pct) &&
             pressure_field(in->release_critical_pct, d->release_critical_pct, 100, &r.release_critical_pct) &&
             pressure_field(in->psi_some_low, d->psi_some_low, 10000, &r.psi_some_low) &&
             pressure_field(in->psi_full_moderate, d->psi_full_moderate, 10000, &r.psi_full_moderate) &&
             pressure_field(in->psi_full_critical, d->psi_full_critical, 10000, &r.psi_full_critical) &&
             pressure_field(in->cgroup_low_pct, d->cgroup_low_pct, 100, &r.cgroup_low_pct) &&
             pressure_field(in->cgroup_moderate_pct, d->cgroup_moderate_pct, 100, &r.cgroup_moderate_pct);
    if (!ok) return FM_E_INVAL;
    *out = r;
    return FM_OK;
}

/* A threshold rule: off, or reached. */
static int reached(int32_t threshold, int32_t value) { return threshold != FM_PRESSURE_OFF && value >= threshold; }

int32_t fm_level_from(const fm_pressure_config *cfg, int32_t some10, int32_t full10, int64_t current, int64_t high,
                      int64_t max, int64_t d_high, int64_t d_max, int64_t d_oom) {
    const fm_pressure_config *c = cfg ? cfg : &fm_pressure_default;
    int32_t lvl = FM_PRESSURE_NONE;
#define RAISE(x) do { if ((x) > lvl) lvl = (x); } while (0)
    if (reached(c->psi_some_low, some10)) RAISE(FM_PRESSURE_LOW);          /* a task waits for memory */
    if (reached(c->psi_full_moderate, full10)) RAISE(FM_PRESSURE_MODERATE); /* all tasks are waiting */
    if (reached(c->psi_full_critical, full10)) RAISE(FM_PRESSURE_CRITICAL);
    int64_t limit = high > 0 ? high : (max > 0 ? max : 0);
    if (limit > 0 && current > 0) {
        if (c->cgroup_low_pct != FM_PRESSURE_OFF && current >= fm_pct(limit, (uint32_t)c->cgroup_low_pct))
            RAISE(FM_PRESSURE_LOW);
        if (c->cgroup_moderate_pct != FM_PRESSURE_OFF && current >= fm_pct(limit, (uint32_t)c->cgroup_moderate_pct))
            RAISE(FM_PRESSURE_MODERATE);
    }
    if (d_high > 0) RAISE(FM_PRESSURE_MODERATE);
    if (d_max > 0 || d_oom > 0) RAISE(FM_PRESSURE_CRITICAL);
#undef RAISE
    return lvl;
}
