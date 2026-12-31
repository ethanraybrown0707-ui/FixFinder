#include <stdio.h>
#include <string.h>
struct box { int size; int code; struct box *left; };
static struct box one = {1, 2, NULL};
int by_text(const char *mode) {
    struct box *box = NULL;
    if (strcmp(mode, "fast") == 0) box = &one;
    puts("one");
    if (strcmp(mode, "fast") == 0) return box->size;
    return 0;
}
int by_not(const char *mode) {
    struct box *box = NULL;
    if (!strcmp(mode, "fast")) box = &one;
    puts("one");
    if (!strcmp(mode, "fast")) return box->size;
    return 0;
}
int by_field_number(struct box *event) {
    struct box *box = NULL;
    if (event->code == 3) box = &one;
    puts("one");
    if (event->code == 3) return box->size;
    return 0;
}
int by_field_nothing(struct box *event) {
    struct box *box = NULL;
    if (event->left != NULL) box = &one;
    puts("one");
    if (event->left != NULL) return box->size;
    return 0;
}
int by_flags(int flags) {
    struct box *box = NULL;
    if (flags & 4) box = &one;
    puts("one");
    if (flags & 4) return box->size;
    return 0;
}
int still_wrong(const char *mode) {
    struct box *box = NULL;
    if (strcmp(mode, "fast") == 0) box = &one;
    if (strcmp(mode, "slow") == 0) return box->size;  // fails: null-used
    return 0;
}
int main(void) { return by_text("a"); }
