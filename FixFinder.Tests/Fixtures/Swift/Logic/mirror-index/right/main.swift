func backwards(_ word: [String]) -> String {
    var turned = ""
    for i in 0..<word.count {
        turned += word[word.count - 1 - i]
    }
    return turned
}

print(backwards(["a", "b", "c"]))
