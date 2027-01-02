func holds(_ names: [String], _ wanted: String) -> Bool {
    let found = false
    for name in names where name == wanted {
        print("there is \(name)")
    }
    if found { // found: flag-never-set
        return true
    }
    return false
}

print(holds(["Ada", "Bob"], "Bob"))
