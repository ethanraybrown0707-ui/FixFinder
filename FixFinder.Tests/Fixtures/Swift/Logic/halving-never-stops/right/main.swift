func merge(_ left: [Int], _ right: [Int]) -> [Int] {
    var merged: [Int] = []
    var i = 0
    var j = 0
    while i < left.count && j < right.count {
        if left[i] <= right[j] {
            merged.append(left[i])
            i += 1
        } else {
            merged.append(right[j])
            j += 1
        }
    }
    return merged + left[i...] + right[j...]
}

func mergeSort(_ items: [Int]) -> [Int] {
    if items.count <= 1 {
        return items
    }
    let middle = items.count / 2
    return merge(mergeSort(Array(items[..<middle])), mergeSort(Array(items[middle...])))
}

print(mergeSort([5, 2, 4, 1, 3]))
