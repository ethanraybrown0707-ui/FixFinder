func countdown(_ number: Int) {
    print(number)
    countdown(number - 1)
}

countdown(3)
