import CoreGraphics
import Foundation

// Succeeds when the program with this number has a window on the screen that is large enough to be its own, and not a menu or an icon.
let program = Int(CommandLine.arguments[1])!
let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
let itsOwn = windows.contains { window in
    guard window[kCGWindowOwnerPID as String] as? Int == program, let bounds = window[kCGWindowBounds as String] as? [String: Double] else { return false }
    return bounds["Width", default: 0] > 400 && bounds["Height", default: 0] > 300
}
exit(itsOwn ? 0 : 1)
