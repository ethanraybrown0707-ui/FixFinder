var marks = [30, 60, 20, 90]
for i in 0..<marks.count {
    if marks[i] < 50 {
        marks.remove(at: i)
    }
}
print(marks)
