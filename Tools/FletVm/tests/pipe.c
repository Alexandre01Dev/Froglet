#include "../Host/native/fletvm_tier.c"

/* A reader may exit just after serve_alive. A broken pipe must fail the write without killing the host. */
int main(void) {
    int pair[2];
    char word[4];
    if (pipe(pair) != 0 || signal(SIGPIPE, SIG_DFL) == SIG_ERR)
        return 1;
    serve_input = pair[1];
    if (!serve_write("frog") || read(pair[0], word, sizeof word) != sizeof word || memcmp(word, "frog", 4))
        return 2;
    close(pair[0]);
    if (serve_write("gone"))
        return 3;
    close(pair[1]);
    struct sigaction action;
    if (sigaction(SIGPIPE, NULL, &action) != 0 || action.sa_handler != SIG_DFL)
        return 4;
    return 0;
}
