class Person {
    let name: String
    weak var friend: Person? = nil
    init(_ name: String) { self.name = name }
}

var made = 0
for i in 0..<1_000_000 {
    let a = Person("a\(i)")
    let b = Person("b\(i)")
    a.friend = b
    b.friend = a
    made += 2
}
print("made \(made) objects, two by two, each holding the other")
