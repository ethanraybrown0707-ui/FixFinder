/* A guard whose call may never come back, beside one that prints and goes on. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

extern void give_up(const char *why);

struct reading { int value; struct reading *next; };

int first_of(struct reading *list) {
    if (list == NULL) give_up("no readings");
    return list->value;
}

int *numbers(int many) {
    int *made = malloc(many * sizeof(int));
    if (!made) {
        fprintf(stderr, "no memory\n");
        give_up("no memory");
    }
    made[0] = 1;
    return made;
}

static void refuse(const char *why) {
    fprintf(stderr, "%s\n", why);
    give_up(why);
}

int refused(struct reading *list) {
    if (list == NULL) refuse("no readings");
    return list->value;
}

int said(struct reading *list) {
    if (list == NULL) printf("no readings\n");
    return list->value;  // fails: null-used
}

static void note(const char *why) {
    fprintf(stderr, "%s\n", why);
}

int noted(struct reading *list) {
    if (list == NULL) note("no readings");
    return list->value;  // fails: null-used
}
