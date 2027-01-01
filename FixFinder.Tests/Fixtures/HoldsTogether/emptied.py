class Shop:
    def __init__(self):
        self.items = [1, 2]

    def take(self):
        del self.items[0]


def served(waiting):
    while waiting:
        print("next:", waiting[0])
        del waiting[0]


def sliced_away(prices):
    while prices:
        prices[:] = prices[1:]
    return prices


def without_the_middle(prices):
    if len(prices) == 4:
        del prices[1:3]
        if len(prices) == 4:
            return "four"
    return "fewer"


def without_one(ages):
    while len(ages) > 0:
        del ages[next(iter(ages))]
    return ages


def given_more(prices):
    if not prices:
        prices[:] = [1, 2]
        return sum(prices) / len(prices)
    return 0


def the_last_one(prices):
    if len(prices) == 1:
        prices.pop()
        if len(prices) == 0:
            return "none left"
    return "some"


def taken_by_the_shop(shop):
    items = shop.items
    while items:
        shop.take()
    return items


def drop_the_first(prices):
    del prices[0]


def average(prices):
    if len(prices) == 0:
        return 0
    drop_the_first(prices)
    return sum(prices) / len(prices)  # fails: division-by-zero


def never_served(waiting):
    while len(waiting) > 0:  # fails: loop-never-ends
        print("next:", waiting[0])


served(["ada", "grace"])
print(sliced_away([1, 2]), without_the_middle([1, 2, 3, 4]), without_one({"ada": 36}), given_more([]), the_last_one([1]), taken_by_the_shop(Shop()))
never_served([])
print(average([1, 2]))
print(average([1]))
