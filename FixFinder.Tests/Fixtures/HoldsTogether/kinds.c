#include <stdio.h>
enum Shade { DARK = 1 << 1, LIGHT = 1 << 2, PALE = DARK | LIGHT, NEXT, ODD = 'a', LAST };
typedef enum { SMALL, LARGE = 5, WIDE } Kind;
enum Shade lighter(enum Shade shade) { if (shade == DARK) { return LIGHT; } return PALE; }
int next(int n) { return 10 / (n - NEXT); }
int seven(void) { return 10 / (NEXT - 7); }  // fails: division-by-zero
int six(void) { return 10 / (WIDE - 6); }  // fails: division-by-zero
int past(void) { return 10 / (LAST - 98); }  // fails: division-by-zero
int kind(void) { enum Shade shade = DARK; Kind size = WIDE; return 10 / (shade - 2) + size; }  // fails: division-by-zero
int hidden(void) { int SMALL = 3; return 10 / (SMALL - 3); }  // fails: division-by-zero
int own(void) { enum { ONE = 1, TWO } count = TWO; return 10 / (count - 2); }  // fails: division-by-zero
int main(void) { printf("%d %d %d %d %d\n", DARK, PALE, NEXT, WIDE, LAST); return 0; }
