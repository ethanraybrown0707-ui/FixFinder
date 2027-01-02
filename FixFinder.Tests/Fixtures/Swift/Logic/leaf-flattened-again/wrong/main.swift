func flatten(_ items: [Any]) -> [Any] {
    var flat: [Any] = []
    for item in items {
        if let inner = item as? [Any] {
            flat += flatten(inner)
        } else {
            flat += flatten([item])
        }
    }
    return flat
}

print(flatten([1, [2, 3]]))
