func grade(_ mark: Int) -> String {
    if mark >= 70 {
        return "first"
    } else if mark >= 40 {
        return "pass"
    }
    return "fail"
}

print(grade(75))
