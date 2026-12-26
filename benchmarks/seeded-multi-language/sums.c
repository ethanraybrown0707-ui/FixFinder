#include <stdio.h>

int sum(const int *values, int count) {
    int total = 0;
    for (int i = 0; i <= count; i++) {
        total += values[i];
    }
    return total;
}

int main(void) {
    int values[3] = {1, 2, 3};
    int zero = 0;
    printf("%d\n", sum(values, 3));
    printf("%d\n", values[1] / zero);
    return 0;
}
