#include <stdio.h>
#include <string.h>
typedef enum { SMALL, LARGE, WIDE } Kind;
typedef struct { const char *title; } Page;
int draw(Kind kind, int rows) {
    static Page page = {""};
    Page *small = NULL;
    Page *large = NULL;
    int width = 0;
    switch (kind) {
        case SMALL: small = &page; break;
        case LARGE: large = &page; break;
        case WIDE: width = 4; break;
    }
    int total = 0;
    for (int row = 0; row < rows; row++) {
        if (kind == SMALL) total += (int) strlen(small->title);
        else if (kind == LARGE) total += (int) strlen(large->title);
        else if (kind == WIDE) total += 8 / width;
    }
    return total;
}
int main(void) { printf("%d\n", draw(WIDE, 2)); return 0; }
