func grade(_ mark: Int) -> String {
    if mark >= 40 {
        return "pass"
    } else if mark >= 70 { // found: never-true
        return "first"
    }
    return "fail"
}

print(grade(75))
