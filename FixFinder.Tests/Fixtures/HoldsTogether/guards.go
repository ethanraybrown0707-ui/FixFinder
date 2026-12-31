// Package main holds guards whose call may never come back, beside ones that print and go on.
package main

import (
	"fmt"
	"testing"

	"example.com/helpers"
)

type node struct{ value int }

func first(all []*node) int {
	var chosen *node
	for _, one := range all {
		if one.value > 3 {
			chosen = one
		}
	}
	if chosen == nil {
		helpers.GiveUp("none")
	}
	return chosen.value
}

func TestFirst(t *testing.T) {
	var chosen *node
	for _, one := range []*node{{1}, {5}} {
		if one.value > 3 {
			chosen = one
		}
	}
	if chosen == nil {
		t.Fatalf("none")
	}
	fmt.Println(chosen.value)
}

func skipped(t *testing.T, all []*node) int {
	var chosen *node
	for _, one := range all {
		if one.value > 3 {
			chosen = one
		}
	}
	if chosen == nil {
		t.Skip("none")
	}
	return chosen.value
}

func said(all []*node) int {
	var chosen *node
	for _, one := range all {
		if one.value > 3 {
			chosen = one
		}
	}
	if chosen == nil {
		fmt.Println("none")
	}
	return chosen.value // fails: null-used
}

func marked(t *testing.T, all []*node) int {
	var chosen *node
	for _, one := range all {
		if one.value > 3 {
			chosen = one
		}
	}
	if chosen == nil {
		t.Errorf("none")
	}
	return chosen.value // fails: null-used
}
