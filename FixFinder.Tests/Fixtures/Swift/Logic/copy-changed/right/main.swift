struct Student {
    let name: String
    var mark: Int
}

var students = [Student(name: "Ada", mark: 50), Student(name: "Alan", mark: 60)]
for index in students.indices {
    students[index].mark += 5
}
print(students[0].mark)
