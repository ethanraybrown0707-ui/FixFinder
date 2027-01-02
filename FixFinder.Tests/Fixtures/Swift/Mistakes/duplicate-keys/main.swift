let names = ["a", "b", "a"]
let places = Dictionary(uniqueKeysWithValues: names.enumerated().map { ($1, $0) })
print(places)
