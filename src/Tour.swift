// The first-run tour: four short steps, each with one thing to try for real.

import AppKit
import SwiftUI

@MainActor
enum Tour {
    private static var window: NSWindow?

    static func show() {
        if window == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 440, height: 380), styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
            w.title = "Welcome to Veylit"
            w.titleVisibility = .hidden; w.titlebarAppearsTransparent = true
            w.isMovableByWindowBackground = true
            w.isReleasedWhenClosed = false
            w.collectionBehavior = [.managed, .fullScreenNone]
            window = w
        }
        window?.contentView = NSHostingView(rootView: TourView())
        window?.center()
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    static func close() { window?.close() }

    /// Debug helper: render one step to a PNG.
    static func snapshot(to path: String, step: Int) {
        let host = NSHostingView(rootView: TourView(step: step))
        window?.contentView = host
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
            guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
            host.cacheDisplay(in: host.bounds, to: rep)
            try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
        }
    }
}

private struct TourStep {
    let symbol: String, title: String, detail: String, action: String
    let run: @MainActor () -> Void

    @MainActor static let all: [TourStep] = [
        TourStep(symbol: "macbook", title: "Meet the notch", detail: "Rest the pointer at the top of the screen, or press ⌃⌥Space. The ? inside lists every shortcut. Your music, next meeting, timers and files live there.", action: "Open It") {
            IslandController.shared?.open(IslandModel.shared.tab)
        },
        TourStep(symbol: "doc.on.clipboard", title: "Everything you copied", detail: "⌃⌥V shows your copies from the last 24 hours, only on this Mac. And if you close an app or move a file by mistake, ⌃⌥Z brings it back.", action: "Show Clipboard") {
            ClipboardController.shared.show()
        },
        TourStep(symbol: "square.and.pencil", title: "A note, anywhere", detail: "⌃⌥N floats a note over whatever you're doing. Type, or paste a picture. The pencil in the island opens it too, and it can save to your Notes app.", action: "Open a Note") {
            NoteWindow.shared.show()
        },
        TourStep(symbol: "paperplane.fill", title: "Send to a Windows PC", detail: "Drag a file onto the notch and pick the PC. Nothing to install on the other side.", action: "Show Drop") {
            IslandController.shared?.open(.drop)
        },
        TourStep(symbol: "light.max", title: "Light that reacts", detail: "Plug in, or wake your Mac, and the screen answers. Pick a style in Settings, under Island.", action: "Play It") {
            LivingLight.shared.previewPower()
        },
    ]
}

private struct TourView: View {
    @State var step = 0
    var body: some View {
        let steps = TourStep.all, s = steps[min(step, steps.count - 1)], last = step == steps.count - 1
        VStack(spacing: 14) {
            Spacer(minLength: 0)
            VStack(spacing: 14) {
                Image(systemName: s.symbol).font(.system(size: 34, weight: .medium)).foregroundStyle(.white)
                    .frame(width: 84, height: 84)
                    .background(RoundedRectangle(cornerRadius: 22, style: .continuous).fill(Color(white: 0.1)))
                    .accessibilityHidden(true)
                Text(s.title).font(.system(size: 22, weight: .bold))
                Text(s.detail).font(.system(size: 13.5)).lineSpacing(2).foregroundStyle(.secondary)
                    .multilineTextAlignment(.center).frame(width: 320, height: 76, alignment: .top)
                Button(s.action) { s.run() }.buttonStyle(.bordered).controlSize(.large)
            }
            .id(step)
            .transition(.opacity.combined(with: .offset(x: 14)))
            Spacer(minLength: 0)
            HStack {
                HStack(spacing: 6) {
                    ForEach(steps.indices, id: \.self) { i in Capsule().fill(Color.primary.opacity(i == step ? 0.7 : 0.18)).frame(width: i == step ? 16 : 6, height: 6) }
                }
                .accessibilityElement().accessibilityLabel("Step \(step + 1) of \(steps.count)")
                Spacer()
                if !last { Button("Skip") { Tour.close() }.buttonStyle(.plain).foregroundStyle(.secondary).padding(.trailing, 8) }
                Button(last ? "Done" : "Next") {
                    if last { Tour.close() } else { withAnimation(Motion.pick(Motion.morph)) { step += 1 } }
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(24)
        .frame(width: 440, height: 380)
    }
}
