#ifndef TEXTS_H
#define TEXTS_H
/* Each makes a text with malloc and gives it. C keeps those of the first eight: they are not the program's to free. */
char *by_cast(int n);
char *by_choice(int n);
char *by_middle(int n);
char *by_hook(int n);
char *by_table(int n);
char *by_struct(int n);
char *by_result(int n);
char *by_address(int n);
const char *kept(int which);
/* These are the program's: frog frees them. */
char *plain(int n);
char *tested(int n);
char *grown(int n);
/** Two that `greet_free` frees, and it counts them. */
char *greet_hello(const char *name);
char *greet_bye(const char *name);
/** This one stays C's, whatever its name. */
char *greet_static(void);
void greet_free(char *text);
int freed(void);
void stir(void);
#endif
