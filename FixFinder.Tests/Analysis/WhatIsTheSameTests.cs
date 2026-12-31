using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// Whether two variables are the same decides a great deal in correct code: <c>if (at == head)</c> is how a list's first node is told from
/// the others, and <c>if (least == INT_MAX)</c> how nothing having been found is. Nothing is said to be null where only the other side of
/// such a test could make it so, and what goes wrong beside them is still found.
/// </summary>
public class WhatIsTheSameTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("a.cpp", """
        #include <iostream>
        using namespace std;
        struct node { int key; node *left; node *right; };
        class Tree {
            node *root;
            int size;
        public:
            Tree() { root = NULL; size = 0; }
            void find() {
                if (root == NULL) { cout << "empty"; return; }
                int x;
                cin >> x;
                node *p = root;
                int found = 0;
                while (p != NULL && found == 0) {
                    if (p->key == x) found = 1;
                    if (found == 0) {
                        if (p->key < x) p = p->right;
                        else p = p->left;
                    }
                }
                if (found == 0) cout << "none";
                else cout << p->key;
            }
        };
        int look(node *root, int x) {
            node *p = root;
            int found = 0;
            while (p != NULL && found == 0) {
                if (p->key == x) found = 1;
                else p = p->right;
            }
            if (found == 0) return -1;
            return p->key;
        }
        int flagged(node *root, int x) {
            node *p = root;
            bool found = false;
            while (p != nullptr && !found) {
                if (p->key == x) found = true;
                else p = p->right;
            }
            if (found) return p->key;
            return -1;
        }
        int wrong(node *root, int x) {
            node *p = root;
            bool found = false;
            while (p != nullptr && !found) {
                if (p->key == x) found = true;
                else p = p->right;
            }
            if (!found) return p->key;
            return -1;
        }
        """, "null-used@53")]
    [InlineData("b.c", """
        #include <stdio.h>
        #include <stdlib.h>
        #define MIN(a, b) ((a) < (b) ? (a) : (b))
        struct node { int data; struct node *next; };
        struct node *first = NULL, *last = NULL;

        struct node *removed(struct node *head, int key) {
            struct node *at = head;
            struct node *before = NULL;
            while (at != NULL && at->data != key) {
                before = at;
                at = at->next;
            }
            if (at == NULL) return head;
            if (at == head) head = at->next;
            else before->next = at->next;
            free(at);
            return head;
        }

        struct node *backwards(struct node *head, int key) {
            struct node *at = head;
            struct node *before = NULL;
            while (at != NULL && at->data != key) {
                before = at;
                at = at->next;
            }
            if (at == NULL) return head;
            if (at != head) head = at->next;
            else before->next = at->next;
            free(at);
            return head;
        }

        void of_a_file(int key) {
            struct node *at = first, *before = NULL;
            while (at != NULL && at->data != key) {
                before = at;
                at = at->next;
            }
            if (at == NULL) return;
            if (at == first) first = at->next;
            else before->next = at->next;
            free(at);
        }

        int through(struct node **root, int key) {
            struct node *at = *root, *before = NULL;
            while (at != NULL && at->data != key) {
                before = at;
                at = at->next;
            }
            if (at == NULL) return 0;
            if (at == *root) *root = at->next;
            else before->next = at->next;
            free(at);
            return 1;
        }

        int smallest(struct node *head) {
            struct node *at = head, *before = NULL, *least = head, *before_least = NULL;
            if (head == NULL) return -1;
            while (at != NULL) {
                if (at->data < least->data) {
                    before_least = before;
                    least = at;
                }
                before = at;
                at = at->next;
            }
            if (least == head) return 0;
            return before_least->data;
        }

        int summed(const int *key, int many) {
            if (key == NULL) many = 0;
            many = MIN(many, 64);
            int total = 0;
            for (int i = 0; i < many; i++) total += key[i];
            return total;
        }
        """, "null-used@30")]
    [InlineData("c.py", """
        class Node:
            def __init__(self, data, next=None):
                self.data = data
                self.next = next


        class Linked:
            def __init__(self):
                self.head = None

            def remove(self, key):
                at = self.head
                before = None
                while at is not None and at.data != key:
                    before = at
                    at = at.next
                if at is None:
                    return
                if at == self.head:
                    self.head = at.next
                else:
                    before.next = at.next


        def removed(head, key):
            at = head
            before = None
            while at is not None and at.data != key:
                before = at
                at = at.next
            if at is None:
                return head
            if at is head:
                return head.next
            before.next = at.next
            return head


        def shortest(graph, wanted):
            least = float("inf")
            came = None
            for name, cost in graph:
                if cost < least:
                    least = cost
                    came = name.lower()
            if least == float("inf"):
                return None
            return came.upper() + wanted
        """, "")]
    [InlineData("d.java", """
        class Linked {
            static class Node { int data; Node next; }
            Node head;

            void remove(int key) {
                Node at = head, before = null;
                while (at != null && at.data != key) {
                    before = at;
                    at = at.next;
                }
                if (at == null) return;
                if (at == head) head = at.next;
                else before.next = at.next;
            }

            static Node removed(Node head, int key) {
                Node at = head, before = null;
                while (at != null && at.data != key) {
                    before = at;
                    at = at.next;
                }
                if (at == null) return head;
                if (at == head) return head.next;
                before.next = at.next;
                return head;
            }

            static int found(Node head, int key) {
                Node at = head;
                int found = 0;
                while (at != null && found == 0) {
                    if (at.data == key) found = 1;
                    else at = at.next;
                }
                if (found == 1) return at.data;
                return -1;
            }
        }
        """, "")]
    [InlineData("e.c", """
        #include <limits.h>
        #include <stddef.h>
        struct node { int data; struct node *next; };

        int cheapest(struct node *head) {
            struct node *best = NULL;
            int least = INT_MAX;
            for (struct node *at = head; at != NULL; at = at->next) {
                if (at->data < least) {
                    least = at->data;
                    best = at;
                }
            }
            if (least == INT_MAX) return -1;
            return best->data;
        }

        int turned(struct node *head) {
            struct node *best = NULL;
            int least = INT_MAX;
            for (struct node *at = head; at != NULL; at = at->next) {
                if (at->data < least) {
                    least = at->data;
                    best = at;
                }
            }
            if (least != INT_MAX) return -1;
            return best->data;
        }

        int summed(const int *key, int many) {
            if (key == NULL) many = 0;
            int total = 0;
            for (int i = 0; i < many; i++) total += key[i];
            return total;
        }

        int once_more(const int *key, int many) {
            if (key == NULL) many = 0;
            int total = 0;
            for (int i = 0; i <= many; i++) total += key[i];
            return total;
        }

        int reset(struct node *head) {
            struct node *best = NULL;
            int least = INT_MAX;
            if (head != NULL) {
                least = head->data;
                best = head;
            }
            least = 3;
            if (least == INT_MAX) return -1;
            return best->data;
        }

        int lowered(struct node *head) {
            struct node *best = NULL;
            int LIMIT = 100, least = LIMIT;
            if (head != NULL) {
                least = head->data;
                best = head;
            }
            LIMIT = 3;
            if (least == LIMIT) return -1;
            return best->data;
        }
        """, "null-used@28 null-used@41 overwritten-before-read@49 never-true@53 null-used@54 null-used@66")]
    [InlineData("f.js", """
        function shortest(graph) {
          let least = Infinity
          let best = null
          for (const key of Object.keys(graph)) {
            if (graph[key] < least) {
              least = graph[key]
              best = { name: key }
            }
          }
          if (least === Infinity) return null
          return best.name
        }

        function placed(list, wanted) {
          let at = -1
          let found = null
          for (let i = 0; i < list.length; i++) {
            if (list[i] === wanted) {
              at = i
              found = { at: i }
            }
          }
          if (at === -1) return null
          return found.at
        }

        function late(list, wanted) {
          let at = -1
          let found = null
          for (let i = 0; i < list.length; i++) {
            if (list[i] === wanted) {
              at = i
              found = { at: i }
            }
          }
          if (at !== -1) return null
          return found.at
        }

        function remove(list, key) {
          let before = null
          let at = list.head
          while (at !== null && at.key !== key) {
            before = at
            at = at.next
          }
          if (at === null) return
          if (at === list.head) {
            list.head = at.next
          } else {
            before.next = at.next
          }
        }

        function changed(list, key) {
          let before = null
          let at = list.head
          list.head = null
          if (at === list.head) return
          before.next = key
        }
        """, "null-used@37 null-used@60")]
    [InlineData("g.c", """
        #include <stddef.h>
        struct point { int x; int y; };
        struct node { int data; struct node *next; };

        int copied(struct point from) {
            int *found = NULL;
            struct point to = from;
            to.x = to.x + 1;
            if (to.x == from.x) return 0;
            return *found;
        }

        int not_copied(struct point *from) {
            int *found = NULL;
            struct point *to = from;
            to->x = to->x + 1;
            if (to->x == from->x) return 0;
            return *found;
        }

        int least_of(struct node *head) {
            struct node *at = head, *best = head, *before = NULL, *before_best = NULL;
            int least = head->data;
            while (at != NULL) {
                if (at->data < least) {
                    least = at->data;
                    before_best = before;
                    best = at;
                }
                before = at;
                at = at->next;
            }
            if (best == head) return 0;
            return before_best->data;
        }

        int not_least_of(struct node *head) {
            struct node *at = head, *best = head, *before = NULL, *before_best = NULL;
            int least = 100;
            while (at != NULL) {
                if (at->data < least) {
                    least = at->data;
                    before_best = before;
                    best = at->next;
                }
                before = at;
                at = at->next;
            }
            if (best == head) return 0;
            return before_best->data;
        }

        struct node *front, *rear;

        int take_least(void) {
            struct node *at, *best, *before, *before_best;
            int least;
            if (front == NULL) return -1;
            at = best = front;
            before = before_best = NULL;
            least = front->data;
            while (at != NULL) {
                if (at->data < least) {
                    least = at->data;
                    before_best = before;
                    best = at;
                }
                before = at;
                at = at->next;
            }
            if (best == front) front = front->next;
            else before_best->next = best->next;
            return least;
        }
        """, "null-used@10 null-used@50")]
    [InlineData("a.c", """
        #include <stdlib.h>
        struct node { int data; struct node *next; };

        struct node *built(const int *all, int many) {
            struct node *head = NULL, *tail = NULL;
            for (int i = 0; i < many; i++) {
                struct node *fresh = malloc(sizeof *fresh);
                if (fresh == NULL) exit(1);
                fresh->data = all[i];
                fresh->next = NULL;
                if (head == NULL) {
                    head = tail = fresh;
                } else {
                    tail->next = fresh;
                    tail = tail->next;
                }
            }
            return head;
        }

        struct node *forgotten(const int *all, int many) {
            struct node *head = NULL, *tail = NULL;
            for (int i = 0; i < many; i++) {
                struct node *fresh = malloc(sizeof *fresh);
                if (fresh == NULL) exit(1);
                fresh->data = all[i];
                fresh->next = NULL;
                if (head == NULL) {
                    head = fresh;
                } else {
                    tail->next = fresh;
                    tail = fresh;
                }
            }
            return head;
        }

        struct node *one_too_far(const int *all, int many) {
            struct node *head = NULL, *tail = NULL;
            for (int i = 0; i < many; i++) {
                struct node *fresh = malloc(sizeof *fresh);
                if (fresh == NULL) exit(1);
                fresh->data = all[i];
                fresh->next = NULL;
                if (head == NULL) {
                    head = tail = fresh;
                } else {
                    tail->next = fresh;
                    tail->next = NULL;
                    tail = tail->next;
                }
            }
            return head;
        }

        struct node *joined(struct node *one, struct node *other) {
            struct node start = { 0, NULL }, *last = &start;
            while (one != NULL && other != NULL) {
                if (one->data <= other->data) {
                    last->next = one;
                    one = one->next;
                } else {
                    last->next = other;
                    other = other->next;
                }
                last = last->next;
            }
            last->next = one != NULL ? one : other;
            return start.next;
        }
        """, "null-used@31")]
    [InlineData("B.java", """
        class B {
            static class Node { int data; Node next; Node(int data) { this.data = data; } }

            static Node built(int[] all) {
                Node head = null, tail = null;
                for (int each : all) {
                    Node fresh = new Node(each);
                    if (head == null) {
                        head = fresh;
                        tail = fresh;
                    } else {
                        tail.next = fresh;
                        tail = tail.next;
                    }
                }
                return head;
            }

            static Node forgotten(int[] all) {
                Node head = null, tail = null;
                for (int each : all) {
                    Node fresh = new Node(each);
                    if (head == null) {
                        head = fresh;
                    } else {
                        tail.next = fresh;
                        tail = tail.next;
                    }
                }
                return head;
            }

            static Node joined(Node one, Node other) {
                Node start = new Node(0), last = start;
                while (one != null && other != null) {
                    if (one.data <= other.data) {
                        last.next = one;
                        one = one.next;
                    } else {
                        last.next = other;
                        other = other.next;
                    }
                    last = last.next;
                }
                last.next = one != null ? one : other;
                return start.next;
            }
        }
        """, "null-used@26")]
    [InlineData("c.py", """
        class Node:
            def __init__(self, data):
                self.data = data
                self.next = None


        def built(items):
            head = None
            tail = None
            for each in items:
                fresh = Node(each)
                if head is None:
                    head = fresh
                    tail = fresh
                else:
                    tail.next = fresh
                    tail = tail.next
            return head


        def forgotten(items):
            head = None
            tail = None
            for each in items:
                fresh = Node(each)
                if head is None:
                    head = fresh
                else:
                    tail.next = fresh
                    tail = tail.next
            return head
        """, "null-used@29")]
    [InlineData("d.js", """
        class Node { constructor(data) { this.data = data; this.next = null } }

        function built(items) {
          let head = null, tail = null
          for (const each of items) {
            const fresh = new Node(each)
            if (head === null) {
              head = fresh
              tail = fresh
            } else {
              tail.next = fresh
              tail = tail.next
            }
          }
          return head
        }

        function forgotten(items) {
          let head = null, tail = null
          for (const each of items) {
            const fresh = new Node(each)
            if (head === null) {
              head = fresh
            } else {
              tail.next = fresh
              tail = tail.next
            }
          }
          return head
        }
        """, "null-used@25")]
    public async Task OnlyWhatCanBeNothingIsSaidToBe(string file, string code, string expected) => await OnlyTheseAreFoundAsync(file, code, expected);

    /// <summary>What <c>Over.java</c> prints was read from Java 21 itself: every claim here agrees with it.</summary>
    [Theory]
    [InlineData("A.java", """
        class A {
            static int one(int[] all) {
                String best = null;
                int least = Integer.MAX_VALUE;
                for (int each : all) if (each < least) { least = each; best = "" + each; }
                if (least != Integer.MAX_VALUE) return -1;
                return best.length();
            }
            static int two(int given) { return 10 / (given - Integer.MAX_VALUE); }
            static int three(long given) { if (given == Long.MIN_VALUE) return 1; return (int) (10 / (Long.MIN_VALUE - given)); }
        }
        """, "null-used@7")]
    [InlineData("B.cs", """
        static class B
        {
            static int One(int[] all)
            {
                string best = null;
                int least = int.MaxValue;
                foreach (int each in all) if (each < least) { least = each; best = "" + each; }
                if (least != int.MaxValue) return -1;
                return best.Length;
            }
            static int Two(int given) => 10 / (given - int.MaxValue);
        }
        """, "null-used@9")]
    [InlineData("c.go", """
        package main

        import "math"

        type node struct{ data int }

        func one(all []node) int {
        	var best *node
        	least := math.MaxInt
        	for i := range all {
        		if all[i].data < least {
        			least = all[i].data
        			best = &all[i]
        		}
        	}
        	if least != math.MaxInt {
        		return -1
        	}
        	return best.data
        }

        func two(given int) int { return 10 / (given - math.MaxInt32) }
        """, "null-used@19")]
    [InlineData("d.js", """
        function one(given) {
          return [1, 2].at(given - Number.MAX_SAFE_INTEGER)
        }
        function two(all) {
          let best = null
          let least = Number.MAX_VALUE
          for (const each of all) if (each < least) { least = each; best = { each } }
          if (least !== Number.MAX_VALUE) return 1
          return best.each
        }
        """, "null-used@9")]
    [InlineData("e.c", """
        #include <limits.h>
        #include <stdint.h>
        int two(int given) { return 10 / (given - INT_MAX); }
        int three(int given) { return 10 / (given - INT32_MIN); }
        int four(int given) { return 10 / (given - SIZE); }
        int five(int given) { if (given > INT_MAX) return 1; return 10 / (INT_MAX - 2147483647); }
        """, "division-by-zero@6")]
    [InlineData("Over.java", """
        class Over {
            static int one() { int big = 2147483647; if (big + 1 < 0) return 1; return 2; }
            static int two() { int big = 2147483647; int more = big + 1; if (more < 0) return 1; return 2; }
            static int three() { int big = 2147483647; big++; if (big > 0) return 1; return 2; }
            static int four() { int big = 2147483647; big += 1; if (big < 0) return 1; return 2; }
            static int five() { long big = 2147483647; big++; if (big > 0) return 1; return 2; }
            static int six() { int side = 100000; int area = side * side; if (area < 0) return 1; if (area == 1410065408) return 3; return 2; }
            static int seven() { int side = 100000; long area = side * side; if (area == 1410065408) return 1; return 2; }
            static int eight() { int side = 100000; long area = (long) side * side; if (area == 10000000000L) return 1; return 2; }
            static int nine() { int least = -2147483648; if (-least < 0) return 1; return 2; }
            static int ten() { int least = -2147483648; if (Math.abs(least) < 0) return 1; return 2; }
            static int eleven() { int least = -2147483648; least -= 1; return 10 / (least - 2147483647); }
            static int twelve(int given) { if (given > 2147483646) { given++; if (given < 0) return 1; return 2; } return 3; }
            static int thirteen(int given) { if (given + 1 < given) return 1; return 2; }
            static int fourteen() { int big = Integer.MAX_VALUE; if (big + 1 < 0) return 1; return 2; }
            static int fifteen() { short big = 32767; big++; if (big < 0) return 1; return 2; }
            static int sixteen() { long big = 9223372036854775807L; if (big + 1 < 0) return 1; return 2; }
            static int seventeen() { int low = 1500000000, high = 1600000000; int middle = (low + high) / 2; if (middle < 0) return 1; return 2; }
            static int eighteen(int low, int high) { if (low > 1500000000 && high > low) { int middle = (low + high) / 2; if (middle < 0) return 1; return 2; } return 3; }
            public static void main(String[] a) {
                System.out.println(one() + " " + two() + " " + three() + " " + four() + " " + five() + " " + six() + " " + seven() + " " + eight() + " " + nine() + " " + ten());
                try { eleven(); System.out.println("none"); } catch (ArithmeticException e) { System.out.println("eleven fails"); }
                System.out.println(twelve(2147483647) + " " + thirteen(2147483647) + " " + fourteen() + " " + fifteen() + " " + sixteen() + " " + seventeen() + " " + eighteen(1600000000, 1700000000));
            }
        }
        """, "integer-overflow@2 integer-overflow@3 integer-overflow@5 integer-overflow@7 integer-overflow@8 integer-overflow@12 division-by-zero@12 integer-overflow@15 always-true@16 integer-overflow@18")]
    public async Task TheLargestNumberOfATypeIsTheNumberItIs(string file, string code, string expected) => await OnlyTheseAreFoundAsync(file, code, expected);

    private async Task OnlyTheseAreFoundAsync(string file, string code, string expected)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (await ReadAsync(path) is not { } program) return;

        Assert.Empty(program.Problems);
        var found = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).Select(finding => $"{finding.CheckId["analysis-".Length..]}@{finding.Span.Line}");
        Assert.Equal(expected, string.Join(" ", found));
    }

    private static async Task<IrProgram?> ReadAsync(string path) => Path.GetExtension(path) switch
    {
        ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
        ".js" => await JavaScriptFrontend.ReadAsync([path]),
        ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
        ".go" => GoFrontend.FindGo(path) is { } go ? await GoFrontend.ReadAsync([path], go) : null,
        ".cs" => await CSharpFrontend.ReadAsync([path]),
        _ => await CFrontend.ReadAsync([path]),
    };
}
