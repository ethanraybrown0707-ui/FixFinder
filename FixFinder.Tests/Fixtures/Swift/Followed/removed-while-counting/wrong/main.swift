var marks = [70, 20, 90]
for i in 0..<marks.count {
    if marks[i] < 40 { // stops: index-out-of-range
        marks.remove(at: i)
    }
}
print(marks)
