package main

import (
	"bytes"
	"fmt"
	"io"
	"os"
)

type Counter struct {
	N    int
	Next *Counter
}

type Bumper interface{ Bump() }

func (counter *Counter) Bump() { counter.N++ }

func touch(given any) {
	if bumper, ok := given.(Bumper); ok {
		bumper.Bump()
	}
}

func after() int {
	counter := &Counter{}
	touch(counter)
	if counter.N == 0 {
		return 1
	}
	return 10 / counter.N
}

func viaVariable() int {
	counter := &Counter{}
	var bumper Bumper = counter
	bumper.Bump()
	if counter.N == 0 {
		return 1
	}
	return 10 / counter.N
}

func linked(counter *Counter) int {
	var kept any = counter.Next
	if kept == nil {
		return 0
	}
	return counter.Next.N
}

func write(out io.Writer) {
	if out != nil {
		out.Write([]byte("done!\n"))
	}
}

func closes(path string) error {
	file := opened(path)
	return finish(file)
}

func opened(path string) *os.File {
	file, err := os.Open(path)
	if err != nil {
		return nil
	}
	return file
}

func finish(closer io.Closer) error {
	return closer.Close()
}

func sameThing(given any, counter *Counter) bool {
	return given == counter
}

func typed(given any) int {
	switch value := given.(type) {
	case *Counter:
		if value == nil {
			return 0
		}
		return value.N
	}
	return 1
}

func empty(values []int) int {
	if values == nil {
		return 0
	}
	return len(values)
}

func handler(given func(int) int) any {
	return given
}

func main() {
	var buffer *bytes.Buffer
	if len(os.Args) > 5 {
		buffer = new(bytes.Buffer)
	}
	if buffer != nil {
		write(buffer)
	}
	var none *Counter
	fmt.Println(after(), viaVariable(), linked(&Counter{}), closes("x") != nil, sameThing(none, nil), typed(none), empty(nil), handler(nil) == nil)
	var trouble error
	fmt.Println(trouble == nil)
}
