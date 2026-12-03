import CoreHaptics
import UIKit

/// The haptic feedback of the ios implementation: what haptics.ios.flet's externs call through the C ABI shims Froglet
/// generates. The shims call these functions on the thread that called Froglet, so they are not isolated to an actor:
/// UIKit's feedback generators belong to the main actor and are reached through a task on it.
public enum FrogletHaptics {
    public static func isAvailable() -> Bool {
        CHHapticEngine.capabilitiesForHardware().supportsHaptics
    }

    public static func vibrate(milliseconds: Int32) -> Bool {
        guard milliseconds > 0, isAvailable() else { return false }
        let heavy = milliseconds >= 40
        Task { @MainActor in
            UIImpactFeedbackGenerator(style: heavy ? .heavy : .light).impactOccurred()
        }
        return true
    }
}
