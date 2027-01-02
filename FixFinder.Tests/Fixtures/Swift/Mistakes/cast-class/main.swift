class Animal {}
class Dog: Animal {}
class Cat: Animal {}
let pets: [Animal] = [Dog(), Cat()]
let dog = pets[1] as! Dog
print(dog)
