#include <iostream>
#include <vector>

int of_prices(const std::vector<int> &prices) {
    auto total = 0;
    for (auto price : prices) {
        total += price;
    }
    return total / prices.size(); // fails: division-by-zero
}

int guarded(const std::vector<int> &prices) {
    if (prices.empty()) {
        return 0;
    }
    auto total = 0;
    for (auto price : prices) {
        total += price;
    }
    return total / prices.size();
}

double in_full(const std::vector<int> &prices) {
    auto total = 0.0;
    for (auto price : prices) {
        total += price;
    }
    return total / prices.size();
}

int main() {
    std::cout << guarded({}) << " " << in_full({}) << std::endl;
    std::cout << of_prices({1, 2, 3}) << std::endl;
    std::cout << of_prices({}) << std::endl;
}
