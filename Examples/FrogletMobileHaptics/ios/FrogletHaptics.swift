import UIKit

/// The haptic feedback of the ios implementation: what haptics.ios.flet's externs call through the C ABI shims Froglet
/// generates. UIKit asks for the main thread.
public enum FrogletHaptics {
    public static func isAvailable() -> Bool {
        UIDevice.current.userInterfaceIdiom == .phone
    }

    public static func vibrate(milliseconds: Int32) -> Bool {
        guard milliseconds > 0 else { return false }
        let generator = UIImpactFeedbackGenerator(style: milliseconds >= 40 ? .heavy : .light)
        generator.impactOccurred()
        return true
    }
}
