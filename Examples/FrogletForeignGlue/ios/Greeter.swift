/// What greeting.ios.flet's externs call, through the shims of FrogletBindings.swift. The shims call it synchronously
/// on the thread that called Froglet, so it is neither async nor isolated to an actor.
public enum Greeter {
    public enum Failure: Error {
        case emptyName
    }

    /// greet(name: "Ada") is "Hello, Ada!"; an empty name throws, and Froglet sees FLET3106 with the error's text.
    public static func greet(name: String) throws -> String {
        guard !name.isEmpty else { throw Failure.emptyName }
        return "Hello, \(name)!"
    }

    /// Quiet from 22:00 to 07:00.
    public static func isQuiet(hour: Int32) -> Bool {
        hour >= 22 || hour < 7
    }
}
