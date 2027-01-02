struct Shelf {
    var books: [String] = []
    var count = 0

    mutating func add(_ title: String) {
        books.append(title)
        count += 1
    }

    mutating func addFirst(_ title: String) {
        books.insert(title, at: 0)
        count += 1
    }
}

var shelf = Shelf()
shelf.add("Emma")
shelf.addFirst("Persuasion")
print(shelf.count)
