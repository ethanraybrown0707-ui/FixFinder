func fetch() async -> Int { return 4 }
func show() {
    let value = fetch()
    print(value)
}
show()
