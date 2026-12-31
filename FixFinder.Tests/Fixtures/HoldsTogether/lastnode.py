class Node:
    def __init__(self, value):
        self.value = value
        self.next = None


class Chain:
    def __init__(self):
        self.head = None

    def add_asked_none(self, value):
        made = Node(value)
        if self.head is None:
            self.head = made
            return
        at = self.head
        before = None
        while at is not None:
            before = at
            at = at.next
        before.next = made

    def add_asked_truth(self, value):
        made = Node(value)
        if not self.head:
            self.head = made
            return
        at = self.head
        before = None
        while at:
            before = at
            at = at.next
        before.next = made

    def add_never_asked(self, value):
        at = self.head
        before = None
        while at is not None:
            before = at
            at = at.next
        before.next = Node(value)  # fails: null-used


def last_of(head):
    if head is None:
        return None
    at = head
    before = None
    while at is not None:
        before = at
        at = at.next
    return before.value


def last_of_truth(head):
    if not head:
        return None
    at = head
    before = None
    while at:
        before = at
        at = at.next
    return before.value


def moved(chain, other):
    if chain.head is None:
        return None
    other.clear()
    at = chain.head
    before = None
    while at is not None:
        before = at
        at = at.next
    return before.value  # fails: null-used


def moved_by_name(chain):
    if chain.head is None:
        return None
    chain.head = chain.head.next
    at = chain.head
    before = None
    while at is not None:
        before = at
        at = at.next
    return before.value  # fails: null-used
