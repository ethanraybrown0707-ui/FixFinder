package main

type cert struct {
	chain []int
	key   int
}
type message struct {
	whole cert
	ready bool
	other bool
}
type state struct {
	want  bool
	other bool
	seen  int
	name  *string
}

func (hs *state) find(limit int) (*cert, error) { return nil, nil }

func (hs *state) send(find func(int) (*cert, error), write func(*message) (int, error)) error {
	if hs.name == nil {
		return nil
	}
	found, err := find(hs.seen)
	if err != nil {
		return err
	}
	if found != nil {
		hs.seen = found.key
	}
	out := new(message)
	out.whole = *found  // fails: null-used
	out.ready = hs.want && len(found.chain) > 0
	out.other = hs.other && len(found.chain) > 1
	if _, err := write(out); err != nil {
		return err
	}
	if len(found.chain) == 0 {
		return nil
	}
	println(found.key)
	return nil
}

func twice(find func(int) (*cert, error), sizes []int) int {
	found, err := find(1)
	if err != nil {
		return 0
	}
	if found != nil {
		println(found.key)
	}
	for _, size := range sizes {
		println(size)
	}
	total := found.key  // fails: null-used
	for _, size := range sizes {
		total += size
	}
	return total + found.key
}

func main() {}
