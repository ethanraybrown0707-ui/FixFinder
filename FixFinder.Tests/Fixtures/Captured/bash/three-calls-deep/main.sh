share() {
  echo $(( $1 / $2 ))
}
show() {
  share "$1" 0
}
main() {
  show 10
}
main
