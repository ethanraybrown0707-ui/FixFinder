// Every shape Swift's code has, in one file that Swift 6.4.4 builds without an error.
import Foundation

@available(*, deprecated, message: "use Mark")
typealias Score = Int

protocol Shape: AnyObject {
    associatedtype Unit
    static var sides: Int { get }
    var name: String { get set }
    func area() -> Double
    init(name: String)
}

extension Shape {
    var shout: String { name.uppercased() }
}

final class Square: Shape, CustomStringConvertible {
    typealias Unit = Double
    static let sides = 4
    var name: String { didSet { changes += 1 } willSet { last = newValue } }
    private(set) var changes = 0
    private var last = ""
    lazy var big: [Int] = { (0..<3).map { $0 * 2 } }()
    weak var beside: Square?
    unowned(unsafe) var under: Square?

    required init(name: String) { self.name = name }
    convenience init?(maybe name: String?) {
        guard let name, !name.isEmpty else { return nil }
        self.init(name: name)
    }
    deinit { _ = name }

    func area() -> Double { 2.5e1 * 0x1F.asDouble }
    var description: String { "\(name) of \(Self.sides) sides, \(String(format: "%.1f", area()))" }
    subscript(place: Int, or other: Int = 0) -> Int {
        get { place < big.count ? big[place] : other }
        set { big[place] = newValue }
    }
    static func == (one: Square, other: Square) -> Bool { one === other || one.name == other.name }
}

extension Int { var asDouble: Double { Double(self) } }

struct Pair<First, Second: Comparable> where First: Hashable {
    let first: First
    var second: Second
    mutating func raise(to other: Second) { if other > second { second = other } }
}

indirect enum Tree<Item> {
    case leaf
    case node(Tree, value: Item, Tree)
    var depth: Int {
        switch self {
        case .leaf: 0
        case let .node(left, _, right): 1 + max(left.depth, right.depth)
        }
    }
}

enum Day: String, CaseIterable { case monday = "mon", tuesday, sunday }

enum BankError: Error { case tooLittle(Int), closed }

@propertyWrapper
struct Clamped {
    private var held: Int
    let limits: ClosedRange<Int>
    init(wrappedValue: Int, _ limits: ClosedRange<Int>) { self.limits = limits; held = min(max(wrappedValue, limits.lowerBound), limits.upperBound) }
    var wrappedValue: Int { get { held } set { held = min(max(newValue, limits.lowerBound), limits.upperBound) } }
}

struct Player { @Clamped(0...100) var health = 120 }

actor Counter {
    private var total = 0
    func add(_ amount: Int = 1) -> Int { total += amount; return total }
    nonisolated func hello() -> String { "hello" }
}

precedencegroup Raising {
    higherThan: MultiplicationPrecedence
    associativity: right
}
infix operator **: Raising
prefix operator √
func ** (base: Double, power: Double) -> Double { pow(base, power) }
prefix func √ (value: Double) -> Double { value.squareRoot() }

@discardableResult
func changed(_ value: inout Int, by amounts: Int..., then after: (Int) -> Int = { $0 }) -> Int {
    defer { value = after(value) }
    for amount in amounts where amount != 0 { value += amount }
    return value
}

func largest<Items: Collection>(_ items: Items) -> Items.Element? where Items.Element: Comparable { items.max() }
func some(_ flag: Bool) -> some Sequence<Int> { flag ? [1, 2] : [3] }
func any(_ shape: any Shape) -> String { shape.name }

func taken(from balance: Int, _ amount: Int) throws -> Int {
    guard amount <= balance else { throw BankError.tooLittle(amount - balance) }
    return balance - amount
}

func later() async throws -> Int {
    async let first = Counter().add(3)
    try await Task.sleep(nanoseconds: 1)
    return await first
}

func allShapes(_ input: Any?, marks: [String: [Int]]) -> String {
    var total = 1_000, mask = 0b1010 & ~0x0F ^ 0o17 | 1 << 2
    let (low, high): (Int, Int) = (1, 9)
    changed(&total, by: 1, 2, 3) { $0 * 2 }
    total &+= 1; mask >>= 1; total = -total + +3

    outer: for (name, all) in marks.sorted(by: { $0.key < $1.key }) {
        for case let mark? in all.map({ Optional($0) }) {
            if mark == low { continue outer } else if mark > high, name.count > 1 { break outer }
        }
    }
    var left = 3
    while left > 0 { left -= 1 }
    repeat { left += 1 } while left < 3
    for step in stride(from: 10, to: 0, by: -2) { total += step }

    switch input {
    case nil: return "nothing"
    case let number as Int where number.isMultiple(of: 2): return "even \(number)"
    case is String, is Character: fallthrough
    case is Double: mask += 1
    case .some(let other): mask += "\(other)".count
    }
    switch (low, high) {
    case (0, _): break
    case (1...5, let top) where top > 3: total += top
    case (..<0, 9...): total = 0
    default: break
    }

    do {
        total = try taken(from: total, 50)
        _ = try? taken(from: 1, 2)
    } catch BankError.tooLittle(let short) where short > 3 {
        total = short
    } catch let error as BankError {
        print(error)
    } catch {
        print(error.localizedDescription)
    }

    let worded = if total > 3 { "many" } else { "few" }
    let text = """
        A text of lines, \(worded), with "quotes", a \\ and \
        a line that goes on.
        """
    let raw = #"raw \n and \#(total)"#
    let pattern = #/[a-z]+(\d+)/#
    let found = text.firstMatch(of: pattern)?.output.1 ?? "none"
    let names = marks.keys.compactMap { key -> String? in key.isEmpty ? nil : key.lowercased() }
    let lengths = names.map(\.count).reduce(0, +)
    let square = Square(maybe: names.first)
    square?.beside?.name = "b"
    let size = square?[0, or: 4] ?? square.map { $0[1] } ?? 0
    if #available(macOS 13, *), let square, case .node = Tree.node(.leaf, value: 1, .leaf) { total += square[0] }
    #if os(Windows) || DEBUG
    total += 1
    #else
    total -= 1
    #endif
    let maker: @Sendable (Int) -> Int = { [lengths, low] (value: Int) -> Int in value + lengths + low }
    assert(size >= 0, "a size is never below 0")
    return raw + found + String(maker(size)) + Day.allCases.map(\.rawValue).joined(separator: ", ") + "\(2.0 ** 3.0) \(√9.0) \(mask)"
}

print(allShapes("text", marks: ["ada": [7, 1], "": []]))
var pair = Pair(first: "a", second: 1)
pair.raise(to: 3)
print(pair.second, Player().health, largest([3, 1])!, Array(some(true)), any(Square(name: "q")), Square(name: "q").shout)
