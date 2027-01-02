let marks = [70, 80, 90]
var total = 0
for i in 0...marks.count {
    total += marks[i] // stops: index-out-of-range
}
print(total)
