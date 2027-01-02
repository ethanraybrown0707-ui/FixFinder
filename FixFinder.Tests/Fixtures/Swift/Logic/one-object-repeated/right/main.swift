final class Seat {
    var taken = false
}

let seats = (0..<3).map { _ in Seat() }
seats[0].taken = true
print(seats[2].taken)
