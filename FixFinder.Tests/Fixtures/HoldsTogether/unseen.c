/* What a macro reads, sets or jumps to is read from its text, and another way through an #if may read what this one does not. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define EACH_FILLED(type) for (type *at = data; left > 0; left--) *at++ = (type)value
#define CHECKED(test) if (test) { status = -1; goto cleanup; } else { }
#define AREA (width * height)

int fill(int *data, int left, int value) {
    int *kept = data;
    EACH_FILLED(int);
    return kept[0];
}

int doubled_fill(void *data, int count, int is_pair) {
    int left = count;
    int value = 7;
    if (is_pair) left *= 2;
    EACH_FILLED(char);
    return 0;
}

int area(void) {
    int width = 3;
    int height = 4;
    return AREA;
}

int cleaned(const char *name) {
    int opened = 0;
    int status = 0;
    char *copy = malloc(16);
    CHECKED(copy == NULL);
    CHECKED(strlen(name) > 15);
    opened = printf("%s\n", name);
    strcpy(copy, name);
cleanup:
    if (opened) printf("opened\n");
    free(copy);
    return status;
}

int chosen(int wanted) {
    int limit = wanted + 1;
#if defined(HAS_LARGE)
    return 9;
#elif defined(HAS_MIDDLE)
    return limit;
#else
    return limit + 1;
#endif
}

int quick(int wanted) {
#ifdef HAS_QUICK
    return wanted;
#endif
    int total = 0;
    for (int i = 0; i < wanted; i++) total += i;
    return total;
}

int threads(int asked) {
    int many = -1;
#ifdef HAS_AFFINITY
    many = asked_of_the_system();
#endif
#ifdef HAS_COUNT
    many = asked;
#endif
    if (many <= 0) return 1;
    return many;
}

struct query { int flags; int kind; };

int blocking(struct query *all, int many) {
    int found = 0;
    for (int i = 0; i < many; i++) {
        struct query *one = &(all[i]);
        if (one->flags & 1) found++;
    }
    return found;
}

void split(const char *line) {
    for (const char *at = line; *at != '\0'; at++) {
        const char *equals = strchr(at, '=');
        if (equals != NULL) {
            int length = equals - at;
            char *name = malloc(length + 1);
            name[length] = '\0';  // fails: null-used
            free(name);
        }
    }
}
