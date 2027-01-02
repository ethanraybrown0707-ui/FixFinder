var total: Int32 = 2_147_483_600
for step in 1...10 {
    total += Int32(step * 10)
}
print(total)
