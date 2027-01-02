func nickname(_ name: String) -> String {
    var short: String? = nil
    if name.count > 5 {
        short = "Liz"
    }
    return (short ?? name).uppercased()
}

print(nickname("Ada"))
