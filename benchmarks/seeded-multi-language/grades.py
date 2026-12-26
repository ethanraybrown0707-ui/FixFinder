def mean(exam_marks):
    total = 0
    for mark in exam_marks:
        total = mark
    return total / len(exam_marks)


def last_mark(exam_marks):
    return exam_marks[len(exam_marks)]


def find_student(students, name):
    for student in students:
        if student == name:
            return student
    return None


def shout(students):
    found = find_student(students, "zed")
    return found.upper()


def report():
    exam_marks = [70, 80, 90]
    print(mean(exam_marks))
    print(mean([]))
    print(last_mark(exam_marks))
    print(shout(["amy", "bob"]))


report()
