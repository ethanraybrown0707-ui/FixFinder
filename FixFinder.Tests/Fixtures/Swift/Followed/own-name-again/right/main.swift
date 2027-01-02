final class Countdown {
    var left = 3

    func run() {
        left -= 1
        if left > 0 {
            run()
        }
    }
}

Countdown().run()
