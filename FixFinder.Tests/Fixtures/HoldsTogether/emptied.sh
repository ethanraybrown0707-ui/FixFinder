#!/bin/bash

served() {
    local waiting=("$@")
    while (( ${#waiting[@]} > 0 )); do
        echo "next: ${waiting[-1]}"
        unset "waiting[-1]"
    done
}

without_one() {
    local all=(1 2)
    unset 'all[0]'
    if (( ${#all[@]} == 2 )); then
        echo two
    else
        echo one
    fi
}

shifted() {
    while (( $# > 0 )); do
        shift
    done
    echo "$#"
}

served ada grace
without_one
shifted a b
