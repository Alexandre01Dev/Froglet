#ifndef SEATS_H
#define SEATS_H
#include <stdbool.h>
typedef struct Seat Seat;
Seat *seat_new(int row);
/** Whether nobody sits there: a question, which frees nothing. */
bool seat_is_free(const Seat *seat);
int seat_can_free(Seat *seat);
void seat_take(Seat *seat);
int seat_row(const Seat *seat);
/** Lets it go. */
void seat_free(Seat *seat);
int seats_alive(void);

typedef struct Door Door;
Door *door_new(void);
void door_open(Door *door);
/** Shuts the door, which is still there. */
void door_close(Door *door);
bool door_is_open(const Door *door);

/** A file is gone once closed. */
typedef struct Log Log;
Log *log_open(const char *name);
int log_close(Log *log);
int logs_open(void);
#endif
