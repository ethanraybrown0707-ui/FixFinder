func share(_ total: Int, among people: Int) -> Int {
    assert(people > 0, "somebody has to share it")
    return total / people
}
print(share(10, among: 0))
