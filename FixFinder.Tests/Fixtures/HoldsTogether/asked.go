package main

const (
	one = iota
	two
	three
)

type page struct {
	kind int
	left *page
	name string
}

func (d *page) first(count int) int {
	width := 0
	switch d.kind {
	case one:
		width = 0
	case two, three:
		width = 4
	}
	switch d.kind {
	case two:
		return count / width
	}
	return 0
}

func (d *page) wrong(count int) int {
	width := 0
	switch d.kind {
	case one:
		width = 0
	case two:
		width = 4
	}
	switch d.kind {
	case three:
		return count / width  // fails: division-by-zero
	}
	return 0
}

func texts(mode string) int {
	var box *page
	if mode == "fast" {
		box = &page{}
	}
	println("one")
	if mode != "fast" {
		return 0
	}
	return box.kind
}

func wrongText(p *page) int {
	var box *page
	if p.name == "fast" {
		box = &page{}
	}
	if p.name == "slow" {
		return box.kind  // fails: null-used
	}
	return 0
}

func main() { println(texts("a"), wrongText(&page{})) }
