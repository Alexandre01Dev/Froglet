/* file_storage.c — the native half of the Froglet package file_storage.
 *
 * A handful of stateless file operations with fixed-width types, so the Froglet side declares one signature for
 * every platform (C's long and off_t change width; int64_t does not). Each call opens the file, does one thing and
 * closes it: no handle outlives a call, so nothing leaks when the program stops and nothing is left open at close.
 *
 * Results: a count or a size (>= 0), or -1 no such file, -2 range outside the file, -3 the system refused.
 * Original code for this package; MIT licence. Windows paths are taken as UTF-8 and converted to UTF-16.
 */
#if !defined(_WIN32)
#define _XOPEN_SOURCE 700
#define _FILE_OFFSET_BITS 64
#endif

#include <errno.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <direct.h>
#include <io.h>
#include <sys/stat.h>
#define FST_EXPORT __declspec(dllexport)
#else
#include <dirent.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <unistd.h>
#define FST_EXPORT __attribute__((visibility("default")))
#endif

#define FST_NOT_FOUND (-1)
#define FST_RANGE (-2)
#define FST_SYSTEM (-3)

#if defined(_WIN32)
/* UTF-8 path to a wide path in a caller buffer; 0 on failure. */
static int fst_wide(const char *path, wchar_t *wide, int capacity) {
    return MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, path, -1, wide, capacity) > 0;
}
static FILE *fst_open(const char *path, const wchar_t *mode) {
    wchar_t wide[1024];
    if (!fst_wide(path, wide, 1024)) return NULL;
    return _wfopen(wide, mode);
}
static int fst_seek(FILE *file, int64_t offset) { return _fseeki64(file, offset, SEEK_SET); }
#define FST_MODE(text) L##text
#else
static FILE *fst_open(const char *path, const char *mode) { return fopen(path, mode); }
static int fst_seek(FILE *file, int64_t offset) { return fseeko(file, (off_t)offset, SEEK_SET); }
#define FST_MODE(text) text
#endif

static int64_t fst_missing_or_system(void) { return errno == ENOENT ? FST_NOT_FOUND : FST_SYSTEM; }

/* Size in bytes of a regular file, or FST_NOT_FOUND. */
FST_EXPORT int64_t fst_size(const char *path) {
#if defined(_WIN32)
    wchar_t wide[1024];
    struct _stat64 info;
    if (!fst_wide(path, wide, 1024)) return FST_SYSTEM;
    if (_wstat64(wide, &info) != 0) return fst_missing_or_system();
    if (!(info.st_mode & _S_IFREG)) return FST_NOT_FOUND;
#else
    struct stat info;
    if (stat(path, &info) != 0) return fst_missing_or_system();
    if (!S_ISREG(info.st_mode)) return FST_NOT_FOUND;
#endif
    return (int64_t)info.st_size;
}

/* Last modification time in seconds since the Unix epoch, or FST_NOT_FOUND. */
FST_EXPORT int64_t fst_modified(const char *path) {
#if defined(_WIN32)
    wchar_t wide[1024];
    struct _stat64 info;
    if (!fst_wide(path, wide, 1024)) return FST_SYSTEM;
    if (_wstat64(wide, &info) != 0) return fst_missing_or_system();
#else
    struct stat info;
    if (stat(path, &info) != 0) return fst_missing_or_system();
#endif
    return (int64_t)info.st_mtime;
}

/* Unix time in seconds. */
FST_EXPORT int64_t fst_now(void) { return (int64_t)time(NULL); }

/* Reads exactly length - skip bytes at offset `at` into buffer + skip. All or nothing: a short file is FST_RANGE. */
FST_EXPORT int64_t fst_read(const char *path, int64_t at, uint8_t *buffer, size_t length, int64_t skip) {
    if (skip < 0 || (uint64_t)skip > length || at < 0) return FST_RANGE;
    size_t count = length - (size_t)skip;
    int64_t size = fst_size(path);
    if (size < 0) return size;
    if (at > size || (uint64_t)count > (uint64_t)(size - at)) return FST_RANGE;
    if (count == 0) return 0;
    FILE *file = fst_open(path, FST_MODE("rb"));
    if (file == NULL) return fst_missing_or_system();
    int64_t result = (int64_t)count;
    if (fst_seek(file, at) != 0 || fread(buffer + skip, 1, count, file) != count) result = FST_RANGE;
    fclose(file);
    return result;
}

/* Writes length bytes at offset `at`, creating the file. `at` beyond the end is FST_RANGE. */
FST_EXPORT int64_t fst_write(const char *path, int64_t at, const uint8_t *buffer, size_t length) {
    if (at < 0) return FST_RANGE;
    int64_t size = fst_size(path);
    if (size == FST_SYSTEM) return FST_SYSTEM;
    if (size < 0) size = 0;
    if (at > size) return FST_RANGE;
    FILE *file = fst_open(path, FST_MODE("r+b"));
    if (file == NULL) file = fst_open(path, FST_MODE("w+b"));
    if (file == NULL) return FST_SYSTEM;
    int64_t result = (int64_t)length;
    if (fst_seek(file, at) != 0) result = FST_SYSTEM;
    else if (length > 0 && fwrite(buffer, 1, length, file) != length) result = FST_SYSTEM;
    if (fclose(file) != 0) result = FST_SYSTEM;
    return result;
}

/* Cuts the file to `size` bytes. */
FST_EXPORT int64_t fst_truncate(const char *path, int64_t size) {
    int64_t current = fst_size(path);
    if (current < 0) return current;
    if (size < 0 || size > current) return FST_RANGE;
#if defined(_WIN32)
    wchar_t wide[1024];
    if (!fst_wide(path, wide, 1024)) return FST_SYSTEM;
    HANDLE handle = CreateFileW(wide, GENERIC_WRITE, 0, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (handle == INVALID_HANDLE_VALUE) return FST_SYSTEM;
    LARGE_INTEGER target;
    target.QuadPart = size;
    int ok = SetFilePointerEx(handle, target, NULL, FILE_BEGIN) && SetEndOfFile(handle);
    CloseHandle(handle);
    return ok ? size : FST_SYSTEM;
#else
    return truncate(path, (off_t)size) == 0 ? size : FST_SYSTEM;
#endif
}

/* Deletes a file. */
FST_EXPORT int64_t fst_remove(const char *path) {
#if defined(_WIN32)
    wchar_t wide[1024];
    if (!fst_wide(path, wide, 1024)) return FST_SYSTEM;
    if (_wremove(wide) == 0) return 0;
#else
    if (unlink(path) == 0) return 0;
#endif
    return fst_missing_or_system();
}

/* Creates a directory and its missing parents. 0 when it exists afterwards. */
FST_EXPORT int64_t fst_make_directory(const char *path) {
    char partial[1024];
    size_t length = strlen(path);
    if (length == 0 || length >= sizeof partial) return FST_SYSTEM;
    memcpy(partial, path, length + 1);
    for (size_t i = 1; i <= length; i++) {
        if (partial[i] != '/' && partial[i] != '\\' && partial[i] != '\0') continue;
        char saved = partial[i];
        partial[i] = '\0';
#if defined(_WIN32)
        wchar_t wide[1024];
        if (fst_wide(partial, wide, 1024)) _wmkdir(wide);
#else
        mkdir(partial, 0700);
#endif
        partial[i] = saved;
    }
#if defined(_WIN32)
    wchar_t wide[1024];
    struct _stat64 info;
    if (!fst_wide(path, wide, 1024) || _wstat64(wide, &info) != 0) return FST_SYSTEM;
    return (info.st_mode & _S_IFDIR) ? 0 : FST_SYSTEM;
#else
    struct stat info;
    if (stat(path, &info) != 0) return FST_SYSTEM;
    return S_ISDIR(info.st_mode) ? 0 : FST_SYSTEM;
#endif
}

/* Removes an empty directory. */
FST_EXPORT int64_t fst_remove_directory(const char *path) {
#if defined(_WIN32)
    wchar_t wide[1024];
    if (!fst_wide(path, wide, 1024)) return FST_SYSTEM;
    if (_wrmdir(wide) == 0) return 0;
#else
    if (rmdir(path) == 0) return 0;
#endif
    return fst_missing_or_system();
}

/* The index-th regular file of a directory in the system's listing order, into a static buffer; NULL past the
 * end. fst_count is the number of regular files. A listing is short (a cache holds a few files), so each call
 * walks the directory again rather than keep a handle open between calls. */
static char fst_name_buffer[1024];

static int64_t fst_walk(const char *directory, int64_t wanted) {
    int64_t seen = 0;
#if defined(_WIN32)
    char pattern[1024];
    wchar_t wide[1024];
    WIN32_FIND_DATAW entry;
    if (snprintf(pattern, sizeof pattern, "%s\\*", directory) >= (int)sizeof pattern) return FST_SYSTEM;
    if (!fst_wide(pattern, wide, 1024)) return FST_SYSTEM;
    HANDLE handle = FindFirstFileW(wide, &entry);
    if (handle == INVALID_HANDLE_VALUE) return FST_NOT_FOUND;
    do {
        if (entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) continue;
        if (seen == wanted) {
            int written = WideCharToMultiByte(CP_UTF8, 0, entry.cFileName, -1, fst_name_buffer,
                                              (int)sizeof fst_name_buffer, NULL, NULL);
            FindClose(handle);
            return written > 0 ? seen : FST_SYSTEM;
        }
        seen++;
    } while (FindNextFileW(handle, &entry));
    FindClose(handle);
#else
    DIR *handle = opendir(directory);
    if (handle == NULL) return FST_NOT_FOUND;
    struct dirent *entry;
    while ((entry = readdir(handle)) != NULL) {
        char full[2048];
        struct stat info;
        if (snprintf(full, sizeof full, "%s/%s", directory, entry->d_name) >= (int)sizeof full) continue;
        if (stat(full, &info) != 0 || !S_ISREG(info.st_mode)) continue;
        if (seen == wanted) {
            size_t length = strlen(entry->d_name);
            if (length >= sizeof fst_name_buffer) { closedir(handle); return FST_SYSTEM; }
            memcpy(fst_name_buffer, entry->d_name, length + 1);
            closedir(handle);
            return seen;
        }
        seen++;
    }
    closedir(handle);
#endif
    return wanted < 0 ? seen : FST_RANGE;
}

FST_EXPORT int64_t fst_count(const char *directory) { return fst_walk(directory, -1); }

FST_EXPORT const char *fst_name(const char *directory, int64_t index) {
    if (index < 0) return NULL;
    return fst_walk(directory, index) == index ? fst_name_buffer : NULL;
}
