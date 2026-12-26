import math


def search(ordered, wanted):
    low, high = 0, len(ordered)
    while low < high:
        middle = (low + high) // 2
        if ordered[middle] < wanted:
            low = middle + 1
        else:
            high = middle
    return low if low < len(ordered) and ordered[low] == wanted else -1


def rises(values):
    count = 0
    for i in range(len(values) - 1):
        if values[i + 1] > values[i]:
            count += 1
    return count


def hours_and_minutes(minutes):
    return minutes // 60, minutes % 60


def is_missing(value):
    return value != value


def peak(values):
    highest = values[0]
    for value in values:
        highest = max(highest, value)
    return highest


def share(part, whole):
    if whole == 0:
        return 0.0
    return part / whole


def last(values):
    return values[-1] if values else None


print(search([1, 3, 5, 7, 9], 7), search([1, 3, 5], 4))
print(rises([1, 2, 2, 5, 3]))
print(hours_and_minutes(135))
print(is_missing(math.nan), is_missing(2.0))
print(peak([-4, -9, -1]))
print(share(1, 4), share(1, 0))
print(last([4, 8]), last([]))
