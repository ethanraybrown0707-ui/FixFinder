struct Temperature {
    let celsius: Double
    let fahrenheit = celsius * 9 / 5 + 32
}
print(Temperature(celsius: 20).fahrenheit)
