package main

type node struct {
	value int
	next  *node
}
type chain struct{ head *node }

func add(list *chain, made *node) {
	if list.head == nil {
		list.head = made
		return
	}
	at := list.head
	var before *node
	for at != nil {
		before = at
		at = at.next
	}
	before.next = made
}

func addNeverAsked(list *chain, made *node) {
	at := list.head
	var before *node
	for at != nil {
		before = at
		at = at.next
	}
	before.next = made  // fails: null-used
}

func star(find func() (*node, error)) (int, error) {
	found, err := find()
	if err != nil {
		return 0, err
	}
	if found != nil {
		println(found.value)
	}
	whole := *found  // fails: null-used
	ready := whole.value > 0 && found.value > 1
	if ready {
		return found.value, nil
	}
	return whole.value, nil
}

func main() {}
