class Node { public int Value; public Node Next; }
class Chain { public Node Head; }
static class LastNode
{
    public static void Add(Chain chain, Node made)
    {
        if (chain.Head == null) { chain.Head = made; return; }
        Node at = chain.Head;
        Node before = null;
        while (at != null) { before = at; at = at.Next; }
        before.Next = made;
    }
    public static void AddNeverAsked(Chain chain, Node made)
    {
        Node at = chain.Head;
        Node before = null;
        while (at != null) { before = at; at = at.Next; }
        before.Next = made;  // fails: null-used
    }
}
