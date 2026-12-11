import Foundation
import AppKit
import Combine

enum RenderTier: Equatable {
    /// Window closed to menu bar, minimized, or app hidden: UI unmounted & timers stopped (0% GPU/UI load).
    case suspendedHidden
    /// Window visible on screen but app unfocused: static calm view, 0 continuous 60fps frames.
    case visibleInactive
    /// Window visible and app active in foreground: full 60fps damped physics & optical breathing.
    case foregroundActive
}

@MainActor
final class RenderLifecycle: ObservableObject {
    @Published private(set) var tier: RenderTier = .foregroundActive
    var onTierChanged: ((RenderTier) -> Void)?

    private var observers: [NSObjectProtocol] = []

    init() {
        let nc = NotificationCenter.default
        let names: [Notification.Name] = [
            NSApplication.didBecomeActiveNotification,
            NSApplication.didResignActiveNotification,
            NSApplication.didHideNotification,
            NSApplication.didUnhideNotification,
            NSWindow.willMiniaturizeNotification,
            NSWindow.didDeminiaturizeNotification,
            NSWindow.willCloseNotification,
            NSWindow.didBecomeKeyNotification
        ]
        for name in names {
            let obs = nc.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor [weak self] in
                    self?.evaluate(delayed: name == NSWindow.willCloseNotification || name == NSWindow.willMiniaturizeNotification)
                }
            }
            observers.append(obs)
        }
        evaluate(delayed: false)
    }

    deinit {
        for obs in observers {
            NotificationCenter.default.removeObserver(obs)
        }
    }

    func markSuspended() {
        applyTier(.suspendedHidden)
    }

    func evaluate(delayed: Bool = false) {
        if delayed {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.06) { [weak self] in
                self?.computeAndApply()
            }
        } else {
            computeAndApply()
        }
    }

    private func computeAndApply() {
        let hasVisibleWindow = NSApp.windows.contains { win in
            win.canBecomeMain && win.isVisible && !win.isMiniaturized
        }

        let next: RenderTier
        if NSApp.isHidden || !hasVisibleWindow {
            next = .suspendedHidden
        } else if NSApp.isActive {
            next = .foregroundActive
        } else {
            next = .visibleInactive
        }
        applyTier(next)
    }

    private func applyTier(_ next: RenderTier) {
        guard next != tier else { return }
        tier = next
        onTierChanged?(next)
    }
}
