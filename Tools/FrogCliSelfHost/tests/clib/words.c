/* Strings: accents, CJK, an emoji, a NUL inside, bytes that are not UTF-8, NULL (c-abi.md, "Strings"). */
#include "words.h"

#include <stdio.h>
#include <string.h>

static void bytes(const char *what, words_status status, words_string *text) {
    printf("%s: status %d, %zu bytes:", what, (int)status, text->length);
    for (size_t index = 0; index < text->length; index++)
        printf(" %02x", (unsigned char)text->utf8[index]);
    printf(", NUL after them: %s\n", text->utf8 != NULL && text->utf8[text->length] == '\0' ? "yes" : "no");
    words_string_free(text);
    printf("  freed: %s\n", text->utf8 == NULL && text->length == 0 ? "empty" : "not empty");
}

int main(void) {
    words_runtime *runtime = NULL;
    if (words_runtime_create(&runtime) != WORDS_OK)
        return 1;
    words_string text = { NULL, 0 };
    const char *mixed = "h\xc3\xa9llo \xe6\x97\xa5\xe6\x9c\xac \xf0\x9f\x90\xb8";
    bytes("shout", words_shout(runtime, mixed, strlen(mixed), &text), &text);
    bytes("echo with a NUL", words_echo(runtime, "a\0b", 3, &text), &text);
    int64_t size = 0;
    printf("size: status %d, %lld\n", (int)words_size(runtime, mixed, strlen(mixed), &size), (long long)size);
    words_status status = words_echo(runtime, "\xff", 1, &text);
    printf("not UTF-8: status %d, code '%s', message '%s'\n", (int)status, words_error_code(runtime), words_error_message(runtime));
    status = words_echo(runtime, "\xed\xa0\x80", 3, &text);
    printf("a surrogate: status %d, code '%s'\n", (int)status, words_error_code(runtime));
    status = words_echo(runtime, NULL, 1, &text);
    printf("NULL with a length: status %d, code '%s'\n", (int)status, words_error_code(runtime));
    bytes("NULL and no length", words_echo(runtime, NULL, 0, &text), &text);
    printf("a NULL result: status %d\n", (int)words_shout(runtime, "x", 1, NULL));
    words_string_free(NULL);
    words_runtime_destroy(runtime);
    return 0;
}
