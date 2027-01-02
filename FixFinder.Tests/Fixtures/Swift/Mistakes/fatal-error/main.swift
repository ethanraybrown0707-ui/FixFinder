func name(of day: Int) -> String {
    switch day {
    case 1: return "Monday"
    default: fatalError("no such day: \(day)")
    }
}
print(name(of: 9))
