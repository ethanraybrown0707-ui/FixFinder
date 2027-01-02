func evaluate(_ tokens: [String]) -> Int {
    var stack: [Int] = []
    for token in tokens {
        if ["+", "-", "*"].contains(token) {
            let a = stack.removeLast()
            let b = stack.removeLast()
            switch token {
            case "+": stack.append(a + b)
            case "-": stack.append(a - b)
            default: stack.append(a * b)
            }
        } else {
            stack.append(Int(token) ?? 0)
        }
    }
    return stack.removeLast()
}

print(evaluate(["10", "2", "-", "3", "*"]))
