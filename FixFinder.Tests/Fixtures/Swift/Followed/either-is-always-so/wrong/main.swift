func passes(_ mark: Int) -> Bool {
    return mark >= 0 || mark <= 100 // found: always-true
}

print(passes(150))
