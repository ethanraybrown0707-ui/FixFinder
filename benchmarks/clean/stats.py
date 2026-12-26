def mean(values):
    if not values:
        return 0.0
    total = 0
    for value in values:
        total += value
    return total / len(values)


def median(values):
    ordered = sorted(values)
    middle = len(ordered) // 2
    if len(ordered) % 2 == 1:
        return ordered[middle]
    return (ordered[middle - 1] + ordered[middle]) / 2


def largest(values):
    best = values[0]
    for value in values[1:]:
        if value > best:
            best = value
    return best


def count_between(values, low, high):
    count = 0
    for value in values:
        if low <= value and value < high:
            count += 1
    return count


def grade(mark):
    if mark >= 70:
        return "first"
    if mark >= 60:
        return "upper second"
    if mark >= 50:
        return "lower second"
    if mark >= 40:
        return "third"
    return "fail"


marks = [72, 58, 64, 39, 81, 55, 40]
print(mean(marks))
print(median(marks))
print(largest(marks))
print(count_between(marks, 50, 70))
print([grade(mark) for mark in marks])
print(mean([]))
