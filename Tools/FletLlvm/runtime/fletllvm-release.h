/* A bounded collection can leave a live black root in the waiting part
 * of the queue. When it loses its last owner, dropping an element can
 * trigger another collection before the rest of the container is clear.
 * A black root at zero tells that collection it can free the storage.
 * Keep the root purple until the release finishes: if the nested pass
 * takes it, it just leaves the buffer. Otherwise the normal end of the
 * release marks it black, ready for the next pass.
 *
 * Only the direct release paths need this. Inside froglet_queue_dead
 * the world already prevents nested collections. The loop over the last
 * record field can release many records; mark each at the top of the
 * loop. The substitutions cover the shared header only. GraphRelease
 * checks the exact call sites and observes the order of the returns. */
#ifndef FLETLLVM_RELEASE_H
#define FLETLLVM_RELEASE_H
#ifdef FROGLET_RT_H
#error "The LLVM release adapter must precede the native runtime header"
#endif

static inline void fletllvm_dropping(unsigned char *state);
#define FLET_LIST_FrogletList froglet_release_list(FrogletList
#define FLET_LIST_froglet_as_list(v) froglet_release_list((fletllvm_dropping(&froglet_as_list(v)->collector), froglet_as_list(v))
#define froglet_release_list(arg) FLET_LIST_##arg)
#define FLET_MAP_FrogletMap froglet_release_map(FrogletMap
#define FLET_MAP_froglet_as_map(v) froglet_release_map((fletllvm_dropping(&froglet_as_map(v)->collector), froglet_as_map(v))
#define froglet_release_map(arg) FLET_MAP_##arg)
#define FLET_COUNT_const froglet_field_count_of(const
#define FLET_COUNT_record froglet_field_count_of((fletllvm_dropping(&record->header.collector), record)
#define FLET_COUNT_from froglet_field_count_of(from
#define FLET_COUNT_a froglet_field_count_of(a
#define FLET_COUNT_cell froglet_field_count_of(cell
#define FLET_COUNT_froglet_as_record froglet_field_count_of(froglet_as_record
#define froglet_field_count_of(arg) FLET_COUNT_##arg)
#include "froglet-rt.h"
#undef froglet_field_count_of
#undef FLET_COUNT_froglet_as_record
#undef FLET_COUNT_cell
#undef FLET_COUNT_a
#undef FLET_COUNT_from
#undef FLET_COUNT_record
#undef FLET_COUNT_const
#undef froglet_release_map
#undef FLET_MAP_froglet_as_map
#undef FLET_MAP_FrogletMap
#undef froglet_release_list
#undef FLET_LIST_froglet_as_list
#undef FLET_LIST_FrogletList

static inline void fletllvm_dropping(unsigned char *state) {
    if (*state == (FROGLET_BUFFERED | FROGLET_BLACK))
        *state = FROGLET_BUFFERED | FROGLET_PURPLE;
}
#endif
