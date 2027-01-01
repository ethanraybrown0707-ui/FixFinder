#include <stdio.h>
#include <stdlib.h>

struct node {
    struct node *prev;
    struct node *next;
};

static struct node *linked(struct node **all, int count) {
    struct node *head = NULL;
    struct node *tail = NULL;
    for (int at = 0; at < count; at++) {
        struct node *each = all[at];
        if ((each->prev = tail) == NULL)
            head = each;
        else
            tail->next = each;
        tail = each;
    }
    return head;
}

static int either(const int *first, const int *last) {
    if (first == NULL && last == NULL) return 0;
    return first != NULL ? *first : *last;
}

static struct node *before_the_last(struct node **all, int count) {
    struct node *tail = NULL;
    for (int at = 0; at < count; at++) tail = all[at];
    return tail->prev; // fails: null-used
}

int main(void) {
    struct node one = {0}, two = {0}, three = {0};
    struct node *all[] = {&one, &two, &three};
    int mark = 7;
    struct node *head = linked(all, 3);
    printf("%d %d %d %d\n", head == &one, two.next == &three, either(NULL, &mark), before_the_last(all, 3) == &two);
    return 0;
}
