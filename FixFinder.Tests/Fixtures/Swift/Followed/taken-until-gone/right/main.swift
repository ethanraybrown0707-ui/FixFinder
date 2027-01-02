var waiting = ["Ada", "Bob"]
while !waiting.isEmpty {
    print(waiting.removeLast())
}
print(waiting.popLast() ?? "nobody")
