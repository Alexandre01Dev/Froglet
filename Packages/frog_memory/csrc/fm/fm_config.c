/// @file fm_config.c
/// @brief Budget reading: `--memory-budget`, `FROG_MEMORY_BUDGET_MB`, saved setting.
#if defined(_MSC_VER) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif
#include "fm_internal.h"

#include <stdlib.h>
#include <string.h>

#define FM_MIB ((int64_t)1 << 20)

static int32_t from_text(const char *s, int64_t *out) {
    int64_t mb;
    if (!fm_parse_decimal(s, FM_BYTES_MAX / FM_MIB, &mb)) return FM_E_INVAL;
    *out = mb * FM_MIB;
    return FM_OK;
}

int32_t fm_config_budget(int argc, const char *const *argv, const char *saved, int64_t *out_bytes,
                         int32_t *out_source) {
    if (!out_bytes || argc < 0 || (argc > 0 && !argv)) return FM_E_INVAL;
    *out_bytes = 0;
    if (out_source) *out_source = FM_SRC_NONE;
    static const char flag[] = "--memory-budget";
    const size_t fl = sizeof flag - 1;
    const char *val = NULL;
    int found = 0;
    for (int i = 1; i < argc; i++) {
        const char *a = argv[i];
        if (!a) continue;
        if (strncmp(a, flag, fl) != 0) continue;
        if (a[fl] == '=') {
            val = a + fl + 1;
            found = 1;
        } else if (a[fl] == 0) {
            val = (i + 1 < argc) ? argv[i + 1] : NULL;
            found = 1;
            if (val) i++;
        }
    }
    int32_t src = FM_SRC_NONE;
    if (found) {
        src = FM_SRC_ARGV;
        if (!val) return FM_E_INVAL;
    } else {
        const char *e = getenv("FROG_MEMORY_BUDGET_MB");
        if (e && *e) {
            val = e;
            src = FM_SRC_ENV;
        } else if (saved && *saved) {
            val = saved;
            src = FM_SRC_SAVED;
        }
    }
    if (src == FM_SRC_NONE) return FM_OK;
    int64_t b = 0;
    int32_t r = from_text(val, &b);
    if (r != FM_OK) return r;
    *out_bytes = b;
    if (out_source) *out_source = src;
    return FM_OK;
}
