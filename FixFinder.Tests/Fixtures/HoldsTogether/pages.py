from enum import Enum
class Kind(Enum):
    SMALL = 1
    LARGE = 2
    WIDE = 3
class Page:
    def __init__(self):
        self.title = ""
def draw(kind, rows):
    small = None
    large = None
    width = 0
    if kind == Kind.SMALL:
        small = Page()
    elif kind == Kind.LARGE:
        large = Page()
    elif kind == Kind.WIDE:
        width = 4
    total = 0
    for row in range(rows):
        if kind == Kind.SMALL:
            total += len(small.title)
        elif kind == Kind.LARGE:
            total += len(large.title)
        elif kind == Kind.WIDE:
            total += 8 // width
    return total
print(draw(Kind.WIDE, 2))
