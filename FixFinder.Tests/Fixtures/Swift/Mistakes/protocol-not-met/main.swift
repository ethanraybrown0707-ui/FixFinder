protocol Shape {
    func area() -> Double
}
struct Square: Shape {
    let side: Double
}
print(Square(side: 2).side)
