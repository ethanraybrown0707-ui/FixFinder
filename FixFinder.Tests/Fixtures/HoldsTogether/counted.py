from elsewhere import give_up, tell


def size(parts, counts):
    total = 0
    held = None
    if counts:
        held = []
    for part in parts:
        if not part and counts:
            held.append(part)
            return -1
        if counts:
            total += len(part)
        else:
            tell(part)
    if counts:
        total += held.count("a")
    return total


def place_of(names, wanted):
    place = None
    found = False
    for at, name in enumerate(names):
        if name == wanted:
            place = at
            found = True
    if not found:
        give_up("nobody")
    return place + 1


def plain(loud):
    held = None
    if loud:
        tell("loud")
    return held.count("a") # fails: null-used
