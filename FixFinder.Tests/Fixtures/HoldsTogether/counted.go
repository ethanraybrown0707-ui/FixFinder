package main

import "example.com/sink"

type Buffer struct{ size int }

func size(parts []string, counts bool) int {
	total := 0
	var held *Buffer
	if counts {
		held = &Buffer{}
	}
	for _, part := range parts {
		if part == "" && counts {
			held.size = 0
			return -1
		}
		if counts {
			total += len(part)
		} else {
			sink.Accept(part)
		}
	}
	if counts {
		total += held.size
	}
	return total
}

func plain(loud bool) int {
	var held *Buffer
	if loud {
		sink.Accept("loud")
	}
	return held.size // fails: null-used
}
