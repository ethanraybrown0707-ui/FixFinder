func between(_ mark: Int) -> Bool {
    return mark < 40 && mark > 70 // found: never-true
}

print(between(50))
