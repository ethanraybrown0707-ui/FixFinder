func show(_ name: String?) {
    guard let name = name else {
        print("no name")
    }
    print(name)
}
show("Ada")
