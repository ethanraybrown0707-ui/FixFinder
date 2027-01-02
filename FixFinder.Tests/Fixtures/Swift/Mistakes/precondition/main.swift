func squareRoot(of number: Double) -> Double {
    precondition(number >= 0, "no root of a negative number")
    return number.squareRoot()
}
print(squareRoot(of: -4))
