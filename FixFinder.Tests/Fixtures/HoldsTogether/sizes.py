"""Every value of an enum is one of its cases, so one asked after each of them has been one of them."""
from enum import Enum, Flag


class Size(Enum):
    SMALL = 1
    LARGE = 2


class Mood(Flag):
    CALM = 1
    LOUD = 2


def all_of_them(size: Size):
    label = None
    if size == Size.SMALL:
        label = "small"
    elif size == Size.LARGE:
        label = "large"
    return label.upper()


def by_match(size: Size):
    label = None
    match size:
        case Size.SMALL:
            label = "small"
        case Size.LARGE:
            label = "large"
    return label.upper()


def one_left_out(size: Size):
    label = None
    if size is Size.SMALL:
        label = "small"
    return label.upper()  # fails: null-used


def or_none(size: Size | None):
    label = None
    if size is Size.SMALL:
        label = "small"
    elif size is Size.LARGE:
        label = "large"
    return label.upper()  # fails: null-used


def both(mood: Mood):
    label = None
    if mood == Mood.CALM:
        label = "calm"
    elif mood == Mood.LOUD:
        label = "loud"
    return label.upper()  # fails: null-used
