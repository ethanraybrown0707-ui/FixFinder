#include <iostream>
enum class Colour : unsigned char { Red, Green };
enum Shade : int { Dark = 3, Light };
struct Page { int size = 1; };
int draw(Colour colour) {
    Page *page = nullptr;
    if (colour == Colour::Red) page = new Page();
    std::cout << "one";
    if (colour == Colour::Red) return page->size;
    return 0;
}
int wrong(Colour colour) {
    Page *page = nullptr;
    if (colour == Colour::Red) page = new Page();
    if (colour == Colour::Green) return page->size;  // fails: null-used
    return 0;
}
int four() { return 10 / (Light - 4); }  // fails: division-by-zero
int main() { return four(); }
