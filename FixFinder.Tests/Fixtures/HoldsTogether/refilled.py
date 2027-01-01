def started(names):
    if not names:
        names.append("ada")
        return 10 / len(names)
    return 0


def filled(prices):
    if not prices:
        prices[:] = [1, 2]
        return sum(prices) / len(prices)
    return 0


def longer(prices):
    if not prices:
        prices += [1]
        return sum(prices) / len(prices)
    return 0


def keep_three(prices):
    del prices[3:]


def trim(prices):
    while len(prices) > 3:
        prices.pop()


def put_in_order(prices):
    prices[:] = sorted(prices)


def cheapest(prices):
    if len(prices) == 0:
        return 0
    put_in_order(prices)
    keep_three(prices)
    trim(prices)
    return sum(prices) / len(prices)


def first_three(prices):
    if len(prices) > 3:
        del prices[3:]
        return sum(prices) / len(prices)
    return 0


def without_the_last(prices):
    if prices:
        del prices[-1]
        return sum(prices) / len(prices)  # fails: division-by-zero
    return 0


print(started([]), filled([]), longer([]), cheapest([5, 1, 3, 2]), first_three([1, 2, 3, 4]), without_the_last([1, 2]))
print(without_the_last([1]))
