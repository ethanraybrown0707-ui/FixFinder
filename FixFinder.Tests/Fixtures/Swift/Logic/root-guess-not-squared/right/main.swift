func squareRoot(_ x: Double, _ closeness: Double) -> Double {
    var guess = x / 2
    while abs(x - guess * guess) > closeness {
        guess = (guess + x / guess) / 2
    }
    return guess
}

print(squareRoot(16.0, 0.001))
