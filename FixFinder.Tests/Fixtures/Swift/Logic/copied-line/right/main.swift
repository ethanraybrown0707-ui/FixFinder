struct Box {
    let width: Int
    let height: Int
}

let box = Box(width: 3, height: 8)
var width = 0
var height = 0
width = box.width
height = box.height
print(width * height)
