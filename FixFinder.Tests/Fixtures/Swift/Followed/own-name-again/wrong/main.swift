final class Countdown {
    var left = 3

    func run() {
        left -= 1
        run() // stops: recursion-never-ends
    }
}

Countdown().run()
