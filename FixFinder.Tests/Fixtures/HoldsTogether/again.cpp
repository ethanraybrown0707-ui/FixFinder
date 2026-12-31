#include <iostream>
struct Node { int key; int size; Node *next; };
void shown(Node *root, int key) {
    Node *found = nullptr;
    for (Node *at = root; at != nullptr; at = at->next) if (at->key == key) found = at;
    std::cout << "found " << found->key;  // fails: null-used
    if (found->size > 3) std::cout << "large";
    std::cout << found->size;
}
int added(Node *root, int key) {
    Node *found = nullptr;
    int total = 0;
    for (Node *at = root; at != nullptr; at = at->next) if (at->key == key) found = at;
    total += found->size;  // fails: null-used
    total += found->key;
    return total;
}
int walked(Node *root, int key) {
    Node *found = nullptr;
    for (Node *at = root; at != nullptr; at = at->next) if (at->key == key) found = at;
    found = found->next;  // fails: null-used
    return found->key;
}
int main() { return 0; }
