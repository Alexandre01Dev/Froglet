/* A constant that frog reads otherwise than this compiler, among others: it is no error of a program that does not name it. */
#ifndef LIMB_H
#define LIMB_H
#if __has_attribute(aligned)
#define LIMB_BITS 64
#else
#define LIMB_BITS 32
#endif
#define LIMB_MAJOR 1
#define LIMB_MINOR 11
#define LIMB_JOINED LIMB_MAJOR.LIMB_MINOR - 2
#define LIMB_QUOTE(text) #text
#define LIMB_TEXT_OF(text) LIMB_QUOTE(text)
#define LIMB_VERSION LIMB_TEXT_OF(LIMB_JOINED)
#include <errno.h>
#if defined(EAGAIN) && EAGAIN > 0
#define LIMB_AGAIN (-EAGAIN)
#else
#define LIMB_AGAIN (-4088)
#endif
int limbs(void);
int is_again(int code);
#endif
