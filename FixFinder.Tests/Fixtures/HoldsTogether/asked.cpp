#include <string>
#include <iostream>
enum class Kind { Small, Large };
struct Page { Kind kind; std::string name; Page *left; int size; };
int byKind(Page *page) {
    Page *box = nullptr;
    if (page->kind == Kind::Small) box = new Page();
    std::cout << "one";
    if (page->kind == Kind::Small) return box->size;
    return 0;
}
int wrongKind(Page *page) {
    Page *box = nullptr;
    if (page->kind == Kind::Small) box = new Page();
    std::cout << "one";
    if (page->kind == Kind::Large) return box->size;  // fails: null-used
    return 0;
}
int byName(const std::string &name) {
    Page *box = nullptr;
    if (name == "fast") box = new Page();
    std::cout << "one";
    if (name != "fast") return 0;
    return box->size;
}
int main() { return byName("a"); }
