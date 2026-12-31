class LastNode {
    static class Node { int value; Node next; Node(int value) { this.value = value; } }
    static class Chain { Node head; }
    Node head;

    void addToOwn(int value) {
        Node made = new Node(value);
        if (head == null) { head = made; return; }
        Node at = head;
        Node before = null;
        while (at != null) { before = at; at = at.next; }
        before.next = made;
    }

    static void addTo(Chain chain, int value) {
        Node made = new Node(value);
        if (chain.head == null) { chain.head = made; return; }
        Node at = chain.head;
        Node before = null;
        while (at != null) { before = at; at = at.next; }
        before.next = made;
    }

    static void addNeverAsked(Chain chain, int value) {
        Node at = chain.head;
        Node before = null;
        while (at != null) { before = at; at = at.next; }
        before.next = new Node(value);  // fails: null-used
    }

    static void addAfterMoving(Chain chain, int value) {
        if (chain.head == null) return;
        chain.head = chain.head.next;
        Node at = chain.head;
        Node before = null;
        while (at != null) { before = at; at = at.next; }
        before.next = new Node(value);  // fails: null-used
    }
}
