func holds(_ names: [String], _ wanted: String) -> Bool {
    var found = false
    for name in names where name == wanted {
        print("there is \(name)")
        found = true
    }
    if found {
        return true
    }
    return false
}

print(holds(["Ada", "Bob"], "Bob"))
