def keep_all(names, run):
    for name in names:
        run(name)


def share_of_those_kept(names):
    kept = []
    keep_all(names, kept.append)
    if len(kept) == 0:
        return 1
    return 10 / len(kept)


def share_of_any_kept(names):
    kept = []
    keep_all(names, kept.append)
    if not kept:
        return 1
    return 10 / len(kept)


def share_when_some_are_kept(names):
    kept = []
    keep_all(names, kept.append)
    if len(kept) > 0:
        return 10 / len(kept)
    return 1


def share_with_no_question(names):
    kept = []
    keep_all(names, kept.append)
    return 10 / len(kept)  # fails: division-by-zero


def share_after_changing_them(names, tidy):
    if len(names) == 0:
        return 1
    tidy(names)
    return 10 / len(names)


def share_of_those_counted(names):
    counted = 0

    def count(name):
        nonlocal counted
        counted += 1

    keep_all(names, count)
    if counted == 0:
        return 1
    return 10 / counted


names = ["Ada", "Grace"]
print(share_of_those_kept(names), share_of_any_kept(names), share_when_some_are_kept(names))
print(share_with_no_question(names), share_after_changing_them(names, list.sort), share_of_those_counted(names))
