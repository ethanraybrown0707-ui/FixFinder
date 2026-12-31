def shares(total, parts, sizes):
    first = total / parts
    for size in sizes:
        first += size
    return first + total / parts


def ask(count):
    parts = 0
    if count > 3:
        parts = count
    for size in range(count):
        print(size)
    first = 10 / parts  # fails: division-by-zero
    for size in range(count):
        print(size)
    return first + 20 / parts


def caught(find):
    found = None
    if find(1):
        found = find(2)
    try:
        print(found.key)
    except AttributeError:
        print("nothing")
    return found.key  # fails: null-used


def either(find, ready):
    found = None
    if find(1):
        found = find(2)
    known = ready and found.key  # fails: null-used
    return found.key, known  # fails: null-used
