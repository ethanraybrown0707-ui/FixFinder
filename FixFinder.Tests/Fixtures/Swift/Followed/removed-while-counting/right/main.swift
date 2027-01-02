var marks = [70, 20, 90]
for i in (0..<marks.count).reversed() {
    if marks[i] < 40 {
        marks.remove(at: i)
    }
}
print(marks)
