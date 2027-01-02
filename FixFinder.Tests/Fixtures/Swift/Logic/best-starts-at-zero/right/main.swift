func warmest(_ temperatures: [Int]) -> Int {
    var best = temperatures[0]
    for temperature in temperatures {
        if temperature > best {
            best = temperature
        }
    }
    return best
}

print(warmest([-7, -3, -9]))
