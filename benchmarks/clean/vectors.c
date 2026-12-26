#include <stdio.h>

double dot(const double *left, const double *right, int count) {
    double total = 0.0;
    for (int i = 0; i < count; i++) {
        total += left[i] * right[i];
    }
    return total;
}

int largest_index(const int *values, int count) {
    int best = 0;
    for (int i = 1; i < count; i++) {
        if (values[i] > values[best]) {
            best = i;
        }
    }
    return best;
}

int main(void) {
    double left[3] = {1.0, 2.0, 3.0};
    double right[3] = {4.0, 5.0, 6.0};
    int values[4] = {7, 2, 9, 4};
    printf("%.1f\n", dot(left, right, 3));
    printf("%d\n", largest_index(values, 4));
    return 0;
}
