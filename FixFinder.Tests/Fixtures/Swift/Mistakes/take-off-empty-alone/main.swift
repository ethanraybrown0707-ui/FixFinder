var waiting = ["Ada"]
for _ in 0..<2 {
    waiting.removeFirst()
}
print(waiting.count)
