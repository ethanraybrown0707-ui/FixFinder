func find(_ items: [String], _ wanted: String) -> Int {
    for i in items.indices {
        if items[i] == wanted {
            return i
        }
    }
    return -1
}

let names = ["Ada", "Alan"]
let place = find(names, "Grace")
if place >= 0 { print(names[place]) }
