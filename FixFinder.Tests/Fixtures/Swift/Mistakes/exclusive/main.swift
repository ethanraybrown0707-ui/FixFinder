var total = 1
func add(_ number: inout Int) {
    number += total
}
add(&total)
print(total)
