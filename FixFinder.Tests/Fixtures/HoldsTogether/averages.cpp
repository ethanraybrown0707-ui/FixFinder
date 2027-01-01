#include <algorithm>
#include <iostream>
#include <numeric>
#include <vector>

int of_nothing(const std::vector<int>& marks) {
    int total = 0;
    for (int mark : marks) total += mark;
    return total / marks.size(); // fails: division-by-zero
}

int asked_first(std::vector<int>& marks) {
    if (marks.empty()) return 0;
    std::sort(marks.begin(), marks.end());
    int total = std::accumulate(marks.begin(), marks.end(), 0);
    return total / marks.size();
}

int asked_if_any(const std::vector<int>& marks) {
    if (!marks.empty()) {
        int total = 0;
        for (int mark : marks) total += mark;
        return total / marks.size();
    }
    return 0;
}

int one_more(std::vector<int> marks) {
    marks.push_back(50);
    return 100 / marks.size();
}

int main() {
    std::vector<int> marks = {70, 80};
    std::cout << of_nothing(marks) << asked_first(marks) << asked_if_any(marks) << one_more(marks) << "\n";
}
