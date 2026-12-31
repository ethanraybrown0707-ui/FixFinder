"""A guard whose call may never come back, beside one that prints and goes on."""
from flask import abort, request
from helpers import find, give_up


def show(user_id=None):
    user = None if user_id is None else find(user_id)
    if user is None:
        abort(404)
    return user.name


def show_with_a_message(user_id=None):
    user = None if user_id is None else find(user_id)
    if user is None:
        print("nobody has that number")
        abort(404)
    return user.name


def length_of(names=None):
    if names is None:
        give_up("no names")
    return len(names)


def first_above(items):
    chosen = None
    for item in items:
        if item > 3:
            chosen = item
    if chosen is None:
        give_up("none above 3")
    return chosen + 1


def opened(path):
    lines = None
    try:
        lines = open(path).readlines()
    except OSError:
        give_up("cannot read it")
    return len(lines)


def refuse(why):
    print(why)
    give_up(why)


def refused(names=None):
    if names is None:
        refuse("no names")
    return len(names)


def printed(names=None):
    if names is None:
        print("no names")
    return names.count("a")  # fails: null-used


def logged(items):
    chosen = None
    for item in items:
        if item > 3:
            chosen = item
    if chosen is None:
        request.logger.warning("none above 3")
    return chosen.bit_length()  # fails: null-used


def noted(why):
    print(why)


def told(names=None):
    if names is None:
        noted("no names")
    return names.count("a")  # fails: null-used
