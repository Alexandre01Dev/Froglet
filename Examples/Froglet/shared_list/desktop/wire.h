/* A conversation with a server over plain HTTP, on a thread of its own, so that the window never waits for it. */
#ifndef WIRE_H
#define WIRE_H

/* Connects to `host` and sends `request`. The number of the conversation, or 0 when there are too many. */
int wire_open(const char *host, int port, const char *request);

/* 0 while it goes on, 1 once the server has ended it, 2 when the server could not be reached. */
int wire_state(int wire);

/* What came since the last time, whole lines only until it has ended. Valid until the next call for this conversation. */
const char *wire_take(int wire);

void wire_close(int wire);

#endif
