#include <stdlib.h>
struct node { int value; struct node *next; };
struct chain { struct node *head; int size; };
void change(struct chain *chain);

void add(struct chain *chain, struct node *made) {
    if (chain->head == NULL) { chain->head = made; return; }
    struct node *at = chain->head;
    struct node *before = NULL;
    while (at != NULL) { before = at; at = at->next; }
    before->next = made;
}

void add_truth(struct chain *chain, struct node *made) {
    if (!chain->head) { chain->head = made; return; }
    chain->size = chain->size + 1;
    struct node *at = chain->head, *before = NULL;
    while (at) { before = at; at = at->next; }
    before->next = made;
}

void add_through(struct node **head, struct node *made) {
    if (*head == NULL) { *head = made; return; }
    struct node *at = *head;
    struct node *before = NULL;
    while (at != NULL) { before = at; at = at->next; }
    before->next = made;
}

void add_never_asked(struct chain *chain, struct node *made) {
    struct node *at = chain->head;
    struct node *before = NULL;
    while (at != NULL) { before = at; at = at->next; }
    before->next = made;  // fails: null-used
}

void add_after_change(struct chain *chain, struct node *made) {
    if (chain->head == NULL) return;
    change(chain);
    struct node *at = chain->head;
    struct node *before = NULL;
    while (at != NULL) { before = at; at = at->next; }
    before->next = made;  // fails: null-used
}
