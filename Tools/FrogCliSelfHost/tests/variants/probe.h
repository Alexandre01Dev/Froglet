#ifndef ARITY_PROBE_H
#define ARITY_PROBE_H
/* How many variants the loaded tables leave without their number of parts; keeps every descriptor for probe_written. */
int probe_unset(void);
/* How many descriptors changed since. */
int probe_written(void);
/* How many times a wrong number of parts was taken, or a right one refused. */
int probe_refused(void);
/* Watch the loaded metadata across the last destroy of an idle domain. */
int probe_track(void);
int probe_remaining(void);
#endif
