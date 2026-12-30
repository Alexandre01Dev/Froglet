func visit() {
    print("open the gate")
    defer { print("close the gate") }

    print("feed the frogs")
}

visit()
