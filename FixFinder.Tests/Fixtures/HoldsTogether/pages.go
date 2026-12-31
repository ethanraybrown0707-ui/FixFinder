package main

type Kind int

const (
	Small Kind = iota
	Large
	Wide
)

type Page struct{ title string }

func draw(kind Kind, rows int) int {
	var small, large *Page
	width := 0
	switch kind {
	case Small:
		small = &Page{}
	case Large:
		large = &Page{}
	case Wide:
		width = 4
	}
	total := 0
	for row := 0; row < rows; row++ {
		if kind == Small {
			total += len(small.title)
		} else if kind == Large {
			total += len(large.title)
		} else if kind == Wide {
			total += 8 / width
		}
	}
	return total
}

func main() { println(draw(Wide, 2)) }
