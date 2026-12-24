/*
 * Where a program failed: `frog run` and `frog test` show the instruction as the compiler shows an error, with its file, its
 * line and what is on it. Included by fletllvm-full-rt.c.
 *
 * The code names an instruction by its number in the module, its site. What it is of the source is in two texts that the
 * program holds only when frog builds it to run it (Tools/FrogCliSelfHost/src/Cli/Places.flet, which says how they are
 * written): they are read once, as the program ends. A program that `frog build` makes has none, and says no place.
 */
#ifndef FLETLLVM_PLACES_H
#define FLETLLVM_PLACES_H

static const char *fletllvm_places = NULL;
static const char *fletllvm_place_files = NULL;

static int32_t fletllvm_site_of(const FrogletStatus *status);

void fletllvm_program_places(const char *places, const char *files) {
    fletllvm_places = places;
    fletllvm_place_files = files;
    froglet_futures_note_sites(fletllvm_site_of);
}

/* What the failure in the status was first seen at, for one that does not say it itself (a runtime failure, a class's
 * instance or a text thrown): each function the failure leaves gives its own instruction, and the first one stays. */
static FROGLET_RT_TLS const char *fletllvm_failed_code = NULL;
static FROGLET_RT_TLS const char *fletllvm_failed_message = NULL;
static FROGLET_RT_TLS int32_t fletllvm_failed_site = -1;

void fletllvm_failed_at(const FrogletStatus *status, int32_t site) {
    if (fletllvm_failed_site >= 0 && fletllvm_failed_code == status->code && fletllvm_failed_message == status->message)
        return;
    fletllvm_failed_code = status->code;
    fletllvm_failed_message = status->message;
    fletllvm_failed_site = site;
}

typedef struct FletLlvmSourcePlace {
    const char *file;
    size_t file_length;
    int64_t start, length;
} FletLlvmSourcePlace;

/* A number of the places: digits of base 32 from '0' on, the lowest first, 32 more on each but the last. */
static int64_t fletllvm_place_number(const char **at) {
    int64_t value = 0;
    int shift = 0;
    for (;;) {
        int digit = **at - '0';
        if (digit < 0 || digit > 63)
            return value;
        (*at)++;
        value += (int64_t)(digit & 31) << shift;
        shift += 5;
        if (digit < 32 || shift > 50)
            return value;
    }
}

/* What comes with frog, `<std.ui>`, is no file of the machine: `start` is the line and the column there, both from 0. */
#define FLETLLVM_PLACE_COLUMNS 65536
static bool fletllvm_place_comes_with_frog(const char *path) { return path[0] == '<'; }

static bool fletllvm_place_of(int32_t site, FletLlvmSourcePlace *place) {
    if (fletllvm_places == NULL || site < 0)
        return false;
    int64_t instruction = 0, file = 0, start = 0;
    for (const char *at = fletllvm_places; *at != 0;) {
        int64_t step = fletllvm_place_number(&at);
        instruction += step / 2;
        if (step % 2 == 1) {
            file = fletllvm_place_number(&at);
            start = 0;
        }
        int64_t moved = fletllvm_place_number(&at);
        start += moved % 2 == 0 ? moved / 2 : -(moved + 1) / 2;
        int64_t length = fletllvm_place_number(&at);
        if (instruction < site)
            continue;
        if (instruction > site)
            return false;
        const char *name = fletllvm_place_files;
        for (; file > 0 && *name != 0; name++)
            file -= *name == '\n';
        place->file = name;
        place->file_length = strcspn(name, "\n");
        place->start = start;
        place->length = length;
        return true;
    }
    return false;
}

/* `error.filePath`: "" for an Error the program did not make at a place of its own. */
static FrogletValue fletllvm_place_file(int32_t site, FrogletStatus *status) {
    FletLlvmSourcePlace place;
    if (!fletllvm_place_of(site, &place))
        return froglet_text_from_cstr("", status);
    return froglet_text_from_utf8((const uint8_t *)place.file, place.file_length, status);
}

/* The bytes of a file, ended by a zero; NULL when it cannot be read. */
static char *fletllvm_place_source(const char *path) {
    FILE *file = NULL;
#ifdef _WIN32
    int wide = MultiByteToWideChar(CP_UTF8, 0, path, -1, NULL, 0);
    wchar_t *name = wide > 0 ? (wchar_t *)malloc((size_t)wide * sizeof *name) : NULL;
    if (name != NULL) {
        MultiByteToWideChar(CP_UTF8, 0, path, -1, name, wide);
        file = _wfopen(name, L"rb");
        free(name);
    }
#else
    file = fopen(path, "rb");
#endif
    if (file == NULL)
        return NULL;
    size_t length = 0, room = 65536;
    char *text = (char *)malloc(room);
    while (text != NULL) {
        length += fread(text + length, 1, room - 1 - length, file);
        if (length < room - 1)
            break;
        room *= 2;
        char *grown = (char *)realloc(text, room);
        if (grown == NULL)
            free(text);
        text = grown;
    }
    fclose(file);
    if (text != NULL)
        text[length] = 0;
    return text;
}

/* How many units of a String the character that starts at `byte` counts for, 0 inside one. */
static inline int fletllvm_place_units(char byte) {
    unsigned char b = (unsigned char)byte;
    return b >= 0xF0 ? 2 : (b & 0xC0) == 0x80 ? 0 : 1;
}

static void fletllvm_place_repeat(char what, int64_t count) {
    for (int64_t i = 0; i < count; i++)
        fputc(what, stderr);
}

/* The path as a person in the current folder writes it, when it is below that folder. frog test, whose folder is another,
 * does it itself (`whole`). */
static const char *fletllvm_place_shown(const char *path, bool whole) {
    char folder[4096];
    if (whole)
        return path;
#ifdef _WIN32
    wchar_t wide[4096];
    DWORD letters = GetCurrentDirectoryW(4096, wide);
    if (letters == 0 || letters >= 4096 || WideCharToMultiByte(CP_UTF8, 0, wide, -1, folder, sizeof folder, NULL, NULL) == 0)
        return path;
    for (char *c = folder; *c != 0; c++)
        *c = *c == '\\' ? '/' : *c;
#else
    if (getcwd(folder, sizeof folder) == NULL)
        return path;
#endif
    size_t length = strlen(folder);
    while (length > 0 && folder[length - 1] == '/')
        length--;
    for (size_t i = 0; i <= length; i++) {
#ifdef _WIN32
        char here = path[i] == '\\' ? '/' : path[i];
#else
        char here = path[i];
#endif
        if (here != (i < length ? folder[i] : '/'))
            return path;
    }
    return path + length + 1;
}

/* The file of a place, on the heap; NULL when there is no memory. */
static char *fletllvm_place_path(const FletLlvmSourcePlace *place) {
    char *path = (char *)malloc(place->file_length + 1);
    if (path != NULL) {
        memcpy(path, place->file, place->file_length);
        path[place->file_length] = 0;
    }
    return path;
}

/* The line of the unit `start` in a file's text, with its number and the units before `start` in it, from 1 and from 0;
 * NULL past the end: what the compiler added to the file. */
static const char *fletllvm_place_line(const char *text, int64_t start, int64_t *number, int64_t *column) {
    const char *line = strncmp(text, "\xEF\xBB\xBF", 3) == 0 ? text + 3 : text;
    int64_t units = 0;
    *number = 1;
    *column = 0;
    for (const char *at = line; *at != 0 && units < start; at++) {
        int more = fletllvm_place_units(*at);
        units += more;
        *column += more;
        if (*at == '\n') {
            (*number)++;
            *column = 0;
            line = at + 1;
        }
    }
    return units < start ? NULL : line;
}

/* Writes "file:line:column " for the instruction `site` on standard output, for a failure that a line tells and that does
 * not end the program; nothing for one that has no place. */
static void fletllvm_print_place(int32_t site) {
    FletLlvmSourcePlace place;
    char *path = fletllvm_place_of(site, &place) ? fletllvm_place_path(&place) : NULL;
    char *text = path != NULL ? fletllvm_place_source(path) : NULL;
    int64_t number, column;
    if (text != NULL && fletllvm_place_line(text, place.start, &number, &column) != NULL)
        printf("%s:%lld:%lld ", path, (long long)number, (long long)column + 1);
    free(text);
    free(path);
}

/* Shows the instruction `site` on standard error: nothing for one that has no place. */
static void fletllvm_say_place(int32_t site, bool whole) {
    FletLlvmSourcePlace place;
    if (!fletllvm_place_of(site, &place))
        return;
    char *path = fletllvm_place_path(&place);
    if (path == NULL)
        return;
    char *text = fletllvm_place_comes_with_frog(path) ? NULL : fletllvm_place_source(path);
    if (text == NULL) {
        if (fletllvm_place_comes_with_frog(path)) {
            long long there = (long long)(place.start / FLETLLVM_PLACE_COLUMNS) + 1;
            fprintf(stderr, "%*s--> %s:%lld:%lld\n", snprintf(NULL, 0, "%lld", there) + 1, "", path, there,
                (long long)(place.start % FLETLLVM_PLACE_COLUMNS) + 1);
        } else {
            fprintf(stderr, "  --> %s\n", fletllvm_place_shown(path, whole));
        }
        free(path);
        return;
    }
    int64_t number, column;
    const char *line = fletllvm_place_line(text, place.start, &number, &column);
    if (line == NULL) {
        free(text);
        free(path);
        return;
    }
    int width = snprintf(NULL, 0, "%lld", (long long)number);
    fprintf(stderr, "%*s--> %s:%lld:%lld\n", width + 1, "", fletllvm_place_shown(path, whole), (long long)number, (long long)column + 1);
    size_t end = strcspn(line, "\n");
    while (end > 0 && strchr(" \t\r", line[end - 1]) != NULL)
        end--;
    int64_t shown = 0;
    fprintf(stderr, "%*s|\n%lld | ", width + 1, "", (long long)number);
    for (size_t i = 0; i < end; i++) {
        shown += fletllvm_place_units(line[i]);
        fputc(line[i] == '\t' ? ' ' : line[i], stderr);
    }
    int64_t before = column < shown ? column : shown;
    int64_t room = shown - before > 1 ? shown - before : 1;
    int64_t under = place.length < 1 ? 1 : place.length < room ? place.length : room;
    fprintf(stderr, "\n%*s| ", width + 1, "");
    fletllvm_place_repeat(' ', before);
    fletllvm_place_repeat('^', under);
    fputc('\n', stderr);
    free(text);
    free(path);
}

#endif
