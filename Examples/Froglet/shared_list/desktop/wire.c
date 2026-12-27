#include "wire.h"

#include <netdb.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/time.h>
#include <unistd.h>

#define WIRES 16
#define MOST (8u << 20)

typedef struct Wire {
    int used, state, left, link;
    char host[256], port[8], *request;
    char *came, *given;
    size_t length, capacity;
} Wire;

static Wire wires[WIRES];
static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;

static void forget(Wire *wire) {
    free(wire->request);
    free(wire->came);
    free(wire->given);
    memset(wire, 0, sizeof *wire);
}

static int connected(const Wire *wire) {
    struct addrinfo asked, *found = NULL;
    memset(&asked, 0, sizeof asked);
    asked.ai_socktype = SOCK_STREAM;
    int link = -1;
    if (getaddrinfo(wire->host, wire->port, &asked, &found) != 0)
        return -1;
    for (struct addrinfo *at = found; at != NULL && link < 0; at = at->ai_next) {
        link = socket(at->ai_family, at->ai_socktype, at->ai_protocol);
        if (link >= 0 && connect(link, at->ai_addr, at->ai_addrlen) != 0) {
            close(link);
            link = -1;
        }
    }
    freeaddrinfo(found);
#ifdef SO_NOSIGPIPE
    int on = 1;
    if (link >= 0)
        setsockopt(link, SOL_SOCKET, SO_NOSIGPIPE, &on, sizeof on);
#endif
    /* The server says something every 15 seconds: one that says nothing for longer is gone. */
    struct timeval wait = { 40, 0 };
    if (link >= 0)
        setsockopt(link, SOL_SOCKET, SO_RCVTIMEO, &wait, sizeof wait);
    return link;
}

static void *talk(void *with) {
    Wire *wire = (Wire *)with;
    int link = connected(wire), fine = link >= 0;
    pthread_mutex_lock(&lock);
    wire->link = link;
    int left = wire->left;
    pthread_mutex_unlock(&lock);
    for (size_t sent = 0, size = strlen(wire->request); fine && !left && sent < size;) {
        ssize_t some = send(link, wire->request + sent, size - sent, 0);
        fine = some > 0;
        sent += fine ? (size_t)some : 0;
    }
    char part[16384];
    ssize_t got;
    while (fine && !left && (got = recv(link, part, sizeof part, 0)) > 0) {
        pthread_mutex_lock(&lock);
        left = wire->left;
        if (wire->length + (size_t)got + 1 > wire->capacity) {
            size_t capacity = (wire->length + (size_t)got + 1) * 2;
            char *grown = capacity > MOST ? NULL : (char *)realloc(wire->came, capacity);
            left |= grown == NULL;
            if (grown != NULL) {
                wire->came = grown;
                wire->capacity = capacity;
            }
        }
        if (!left) {
            memcpy(wire->came + wire->length, part, (size_t)got);
            wire->length += (size_t)got;
        }
        pthread_mutex_unlock(&lock);
    }
    pthread_mutex_lock(&lock);
    if (link >= 0)
        close(link);
    wire->link = -1;
    wire->state = fine ? 1 : 2;
    if (wire->left)
        forget(wire);
    pthread_mutex_unlock(&lock);
    return NULL;
}

int wire_open(const char *host, int port, const char *request) {
    pthread_mutex_lock(&lock);
    int at = 0;
    while (at < WIRES && wires[at].used)
        at++;
    Wire *wire = at < WIRES ? &wires[at] : NULL;
    if (wire != NULL) {
        pthread_t thread;
        snprintf(wire->host, sizeof wire->host, "%s", host);
        snprintf(wire->port, sizeof wire->port, "%d", port);
        wire->request = strdup(request);
        wire->link = -1;
        wire->used = wire->request != NULL && pthread_create(&thread, NULL, talk, wire) == 0;
        if (wire->used)
            pthread_detach(thread);
        else
            forget(wire);
    }
    pthread_mutex_unlock(&lock);
    return wire != NULL && wire->used ? at + 1 : 0;
}

int wire_state(int wire) {
    if (wire < 1 || wire > WIRES)
        return 2;
    pthread_mutex_lock(&lock);
    int state = wires[wire - 1].state;
    pthread_mutex_unlock(&lock);
    return state;
}

const char *wire_take(int number) {
    if (number < 1 || number > WIRES)
        return "";
    Wire *wire = &wires[number - 1];
    pthread_mutex_lock(&lock);
    size_t taken = wire->length;
    while (wire->state == 0 && taken > 0 && wire->came[taken - 1] != '\n')
        taken--;
    free(wire->given);
    wire->given = (char *)malloc(taken + 1);
    if (wire->given != NULL) {
        if (taken > 0)
            memcpy(wire->given, wire->came, taken);
        wire->given[taken] = '\0';
        wire->length -= taken;
        if (wire->length > 0)
            memmove(wire->came, wire->came + taken, wire->length);
    }
    const char *given = wire->given;
    pthread_mutex_unlock(&lock);
    return given != NULL ? given : "";
}

void wire_close(int number) {
    if (number < 1 || number > WIRES)
        return;
    Wire *wire = &wires[number - 1];
    pthread_mutex_lock(&lock);
    if (wire->state != 0) {
        forget(wire);
    } else {
        /* Its thread may be waiting for the server: that ends, and the thread forgets the rest. */
        wire->left = 1;
        if (wire->link >= 0)
            shutdown(wire->link, SHUT_RDWR);
    }
    pthread_mutex_unlock(&lock);
}
