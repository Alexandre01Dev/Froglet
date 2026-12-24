#include "seats.h"
#include <stdlib.h>
struct Seat { int row; bool taken; };
struct Door { bool open; };
struct Log { int lines; };
static int alive, logs;
Seat *seat_new(int row) { Seat *seat = calloc(1, sizeof *seat); seat->row = row; alive++; return seat; }
bool seat_is_free(const Seat *seat) { return !seat->taken; }
int seat_can_free(Seat *seat) { return seat->taken; }
void seat_take(Seat *seat) { seat->taken = true; }
int seat_row(const Seat *seat) { return seat->row; }
void seat_free(Seat *seat) { alive--; free(seat); }
int seats_alive(void) { return alive; }
Door *door_new(void) { return calloc(1, sizeof(Door)); }
void door_open(Door *door) { door->open = true; }
void door_close(Door *door) { door->open = false; }
bool door_is_open(const Door *door) { return door->open; }
Log *log_open(const char *name) { (void)name; logs++; return calloc(1, sizeof(Log)); }
int log_close(Log *log) { logs--; free(log); return 0; }
int logs_open(void) { return logs; }
