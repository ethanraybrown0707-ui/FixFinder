class Box:
    def size(self):
        return 1


def by_text(mode):
    box = None
    if mode == "fast":
        box = Box()
    print("one")
    if mode == "fast":
        return box.size()
    return 0


def by_other_text(mode):
    box = Box()
    if mode == "slow":
        box = None
    print("one")
    if mode == "fast":
        return box.size()
    return 0


def by_field_text(event):
    box = None
    if event.type == "fast":
        box = Box()
    print("one")
    if event.type == "fast":
        return box.size()
    return 0


def by_field_number(event):
    box = None
    if event.code == 3:
        box = Box()
    print("one")
    if event.code == 3:
        return box.size()
    return 0


def by_field_truth(event):
    box = None
    if event.ready:
        box = Box()
    print("one")
    if event.ready:
        return box.size()
    return 0


def by_field_nothing(event):
    box = None
    if event.left is not None:
        box = Box()
    print("one")
    if event.left is not None:
        return box.size()
    return 0


def by_truth_then_nothing(mode):
    box = Box()
    if mode is None:
        box = None
    print("one")
    if mode:
        return box.size()
    return 0


def by_nothing_after_truth(mode):
    box = None
    if mode:
        box = Box()
    print("one")
    if mode is None:
        return 0
    if mode:
        return box.size()
    return 0


def by_truth_and_none(mode):
    box = Box()
    if mode:
        box = None
    print("one")
    if mode is None:
        return box.size()
    return 0


def by_text_and_none(mode):
    box = Box()
    if mode == "fast":
        box = None
    print("one")
    if mode is None:
        return box.size()
    return 0


def by_text_and_truth(mode):
    box = None
    if mode:
        box = Box()
    print("one")
    if mode == "fast":
        return box.size()
    return 0


def by_method(name):
    box = None
    if name.startswith("a"):
        box = Box()
    print("one")
    if name.startswith("a"):
        return box.size()
    return 0


def by_membership(name, names):
    box = None
    if name in names:
        box = Box()
    print("one")
    if name in names:
        return box.size()
    return 0


def by_two_names(one, two):
    box = None
    if one == two:
        box = Box()
    print("one")
    if one == two:
        return box.size()
    return 0


def by_given_flag(kind, rows):
    box = None
    wide = kind == "wide"
    if wide:
        box = Box()
    print("one")
    if wide:
        return box.size()
    return 0


def still_wrong(mode):
    box = None
    if mode == "fast":
        box = Box()
    if mode == "slow":
        return box.size()  # fails: null-used
    return 0


def still_wrong_when_changed(mode):
    box = None
    if mode == "fast":
        box = Box()
    mode = input()
    if mode == "fast":
        return box.size()  # fails: null-used
    return 0
