#include "notes.h"
#include <sqlite3.h>
#include <stdlib.h>
struct Notes { sqlite3 *db; };
Notes *notes_open(const char *path) {
    Notes *notes = calloc(1, sizeof *notes);
    if (sqlite3_open(path, &notes->db) != SQLITE_OK) { free(notes); return NULL; }
    sqlite3_exec(notes->db, "create table if not exists notes(id integer primary key, text text)", NULL, NULL, NULL);
    return notes;
}
void notes_close(Notes *notes) { sqlite3_close(notes->db); free(notes); }
long notes_add(Notes *notes, const char *text) {
    sqlite3_stmt *add;
    sqlite3_prepare_v2(notes->db, "insert into notes(text) values (?)", -1, &add, NULL);
    sqlite3_bind_text(add, 1, text, -1, SQLITE_TRANSIENT);
    sqlite3_step(add);
    sqlite3_finalize(add);
    return (long)sqlite3_last_insert_rowid(notes->db);
}
int notes_count(const Notes *notes) {
    sqlite3_stmt *count;
    sqlite3_prepare_v2(notes->db, "select count(*) from notes", -1, &count, NULL);
    sqlite3_step(count);
    int all = sqlite3_column_int(count, 0);
    sqlite3_finalize(count);
    return all;
}
void notes_each(const Notes *notes, void (*each)(void *user, long number, const char *text), void *user) {
    sqlite3_stmt *all;
    sqlite3_prepare_v2(notes->db, "select id, text from notes order by id", -1, &all, NULL);
    while (sqlite3_step(all) == SQLITE_ROW) each(user, (long)sqlite3_column_int64(all, 0), (const char *)sqlite3_column_text(all, 1));
    sqlite3_finalize(all);
}
