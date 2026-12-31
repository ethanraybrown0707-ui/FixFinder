#include <stddef.h>

/* new, class and delete are names in C like any other, and a variable may be called what its struct is. */
struct box { int size; struct box *next; };

int first_size(struct box *class) {
    struct box *box = NULL;
    int new = 0;

    if (class != NULL) box = class;
    if (box != NULL) new = box->size;
    return new;
}

int last_size(struct box *delete) {
    struct box *box = NULL;

    if (delete != NULL && delete->size > 0) box = delete;
    return box->size; // fails: null-used
}
