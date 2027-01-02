#!/bin/bash
# Opens the Axiom a package holds, as a person would, and fails unless its window comes up and is still there five seconds later.
# Says how long the window took and the memory it held, and keeps a picture of the screen in packaged/.
#
#   open-packaged-axiom.sh <the program> [<the picture's name>]
set -euo pipefail

program="$1"
picture="${2:-axiom}"
here="$(cd "$(dirname "$0")" && pwd)"
mkdir -p packaged
export AXIOM_DATA_FOLDER="$(mktemp -d)"

# Built once: started from its source each time, it would add its own second to the time the window took.
if [[ "$(uname -s)" == Darwin ]]; then
  has_a_window="$(mktemp -d)/window-of"
  swiftc "$here/window-of.swift" -o "$has_a_window"
fi

window_is_up() {
  if [[ "$(uname -s)" == Darwin ]]; then "$has_a_window" "$1" > /dev/null 2>&1; else xdotool search --onlyvisible --pid "$1" > /dev/null 2>&1; fi
}

for try in 1 2 3; do
  started=$(python3 -c 'import time; print(time.time())')
  "$program" > "packaged/$picture.log" 2>&1 &
  axiom=$!

  for _ in $(seq 1 300); do
    window_is_up "$axiom" && break
    kill -0 "$axiom" 2> /dev/null || break
    sleep 0.1
  done
  if ! window_is_up "$axiom"; then
    echo "Axiom's window did not come up. It said:"
    cat "packaged/$picture.log"
    kill "$axiom" 2> /dev/null || true
    exit 1
  fi
  python3 -c "import time; print(f'try $try: its window was there after {time.time() - $started:.2f} s')"

  sleep 5
  if ! kill -0 "$axiom" 2> /dev/null; then
    echo "Axiom stopped by itself after its window came up. It said:"
    cat "packaged/$picture.log"
    exit 1
  fi
  echo "try $try: $(($(ps -o rss= -p "$axiom") / 1024)) MB held"
  if [[ "$try" == 1 ]]; then
    if [[ "$(uname -s)" == Darwin ]]; then screencapture -x "packaged/$picture.png" || echo "no picture could be taken"; else import -window root "packaged/$picture.png"; fi
  fi
  kill "$axiom"
  wait "$axiom" 2> /dev/null || true
done
