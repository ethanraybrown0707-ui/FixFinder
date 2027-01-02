func toBase(_ start: Int, _ base: Int) -> String {
    let digits = Array("0123456789ABCDEF").map { String($0) }
    var number = start
    var result = ""
    while number > 0 {
        result = digits[number % base] + result
        number /= base
    }
    return result
}

print(toBase(3005, 16))
