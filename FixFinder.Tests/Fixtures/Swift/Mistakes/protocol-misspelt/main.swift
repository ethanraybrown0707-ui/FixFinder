protocol Shape {
    func area() -> Double
}
struct Square: Shape {
    let side: Double
    func aera() -> Double { return side * side }
}
print(Square(side: 2).side)
