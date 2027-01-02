var waiting = ["Ada", "Bob"]
while !waiting.isEmpty {
    print(waiting.removeLast())
}
print(waiting.removeLast()) // stops: empty-collection
