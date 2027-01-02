final class Seat {
    var taken = false
}

let seats = Array(repeating: Seat(), count: 3)
seats[0].taken = true
print(seats[2].taken)
