import SwiftUI
import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    var statusItem: NSStatusItem?
    let startMinimized = CommandLine.arguments.contains("--minimized")
    var onShowWindow: (() -> Void)?
    var onHideWindow: (() -> Void)?

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.appearance = NSAppearance(named: .darkAqua)

        if let icnsPath = Bundle.main.path(forResource: "AppIcon", ofType: "icns"),
           let icon = NSImage(contentsOfFile: icnsPath) {
            NSApp.applicationIconImage = icon
        }

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let btn = item.button {
            btn.image = NSImage(systemSymbolName: "sun.horizon.fill", accessibilityDescription: "声屿")
            btn.action = #selector(showMainWindow)
            btn.target = self
        }
        let menu = NSMenu()
        menu.addItem(NSMenuItem(title: "打开声屿", action: #selector(showMainWindow), keyEquivalent: "o"))
        menu.addItem(NSMenuItem.separator())
        menu.addItem(NSMenuItem(title: "退出 声屿", action: #selector(quitApp), keyEquivalent: "q"))
        item.menu = menu
        self.statusItem = item

        if startMinimized {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
                for win in NSApp.windows {
                    if win.canBecomeMain {
                        win.orderOut(nil)
                    }
                }
                self?.onHideWindow?()
            }
        } else {
            NSApp.activate(ignoringOtherApps: true)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [weak self] in
                self?.onShowWindow?()
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        onHideWindow?()
        return false
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag {
            showMainWindow()
        }
        return true
    }

    @objc func showMainWindow() {
        NSApp.activate(ignoringOtherApps: true)
        for win in NSApp.windows {
            if win.canBecomeMain {
                win.makeKeyAndOrderFront(nil)
            }
        }
        onShowWindow?()
    }

    @objc func quitApp() {
        NSApp.terminate(nil)
    }
}

@main
struct LanMediaControllerApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate
    @StateObject private var engine = SyncEngine()
    @StateObject private var lifecycle = RenderLifecycle()

    var body: some Scene {
        WindowGroup("声屿") {
            ContentView(engine: engine, lifecycle: lifecycle)
                .onAppear {
                    lifecycle.onTierChanged = { tier in
                        engine.setForegroundUIActive(tier != .suspendedHidden)
                    }
                    appDelegate.onShowWindow = {
                        Task { @MainActor in
                            lifecycle.evaluate(delayed: false)
                            engine.setForegroundUIActive(true)
                        }
                    }
                    appDelegate.onHideWindow = {
                        Task { @MainActor in
                            lifecycle.markSuspended()
                            engine.setForegroundUIActive(false)
                        }
                    }
                    #if ISLE_PREVIEW
                    DispatchQueue.main.asyncAfter(deadline: .now() + 3) {
                        guard let view = NSApp.windows.first(where: { $0.canBecomeMain })?.contentView,
                              let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(1) }
                        view.cacheDisplay(in: view.bounds, to: rep)
                        guard let data = rep.representation(using: .png, properties: [:]) else { exit(1) }
                        do { try data.write(to: URL(fileURLWithPath: CommandLine.arguments[1])) }
                        catch { exit(1) }
                        exit(0)
                    }
                    #else
                    engine.start()
                    #endif
                    if appDelegate.startMinimized {
                        lifecycle.markSuspended()
                        engine.setForegroundUIActive(false)
                    }
                }
        }
        .defaultSize(width: 1060, height: 686)
        .windowResizability(.contentMinSize)
        .windowStyle(.hiddenTitleBar)
        .commands { CommandGroup(replacing: .newItem) {} }
    }
}
