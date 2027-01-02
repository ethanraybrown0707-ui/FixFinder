func share(_ total: Int, among people: Int) -> Int {
    precondition(people > 0, "there has to be someone to share with")
    return total / people
}

print(share(12, among: 0)) // stops: contract-broken
