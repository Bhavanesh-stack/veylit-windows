// Veylit Drop — help. The few Windows settings that decide whether a PC can be
// found, in the order most likely to fix what just happened. Shown inside the
// island (it stays open while you walk over to the PC) and in Settings.

import SwiftUI

/// What went wrong, or `setup` when someone just wants the steps.
enum DropTrouble: Equatable {
    case setup, notFound, unreachable, refused, declined, slow, dropped, push

    var title: String {
        switch self {
        case .setup: return "Get your PC ready"
        case .notFound: return "PC not showing up?"
        case .unreachable: return "The PC didn't answer"
        case .refused: return "The PC turned this Mac away"
        case .declined: return "Can't see the request on the PC?"
        case .slow: return "Make it faster with Wi-Fi"
        case .dropped: return "The connection dropped"
        case .push: return "The PC wasn't ready to receive"
        }
    }

    /// Short enough for a transfer's row; nil keeps the original message.
    var summary: String? {
        switch self {
        case .unreachable, .dropped, .push: return title
        case .refused: return "The PC refused the connection"
        default: return nil
        }
    }

    var steps: [DropStep] {
        switch self {
        case .setup, .notFound, .refused: return [.sharing, .network, .together]
        case .unreachable: return [.network, .sharing, .together]
        case .declined: return [.prompt, .sharing, .network]
        case .slow: return [.network, .together, .sharing]
        case .dropped: return [.awake, .together, .network]
        case .push: return [.receive, .together, .sharing]
        }
    }

    /// Which help fits a failed send. Nil when the PC has nothing to do with it
    /// (a file that moved, say).
    static func from(_ error: Error, method: DropMethod, during phase: DropTransfer.Phase) -> DropTrouble? {
        if case .io = error as? DropError { return nil }
        if phase == .preparing { return nil }
        if phase == .sending { return .dropped }
        if method == .bluetoothPush { return .push }
        if case .refused = error as? DropError { return .refused }
        return phase == .waiting ? .declined : .unreachable
    }
}

enum DropStep: Identifiable {
    case sharing, network, together, prompt, awake, receive
    var id: Self { self }

    var symbol: String {
        switch self {
        case .sharing: return "square.and.arrow.up"
        case .network: return "lock.fill"
        case .together: return "wifi"
        case .prompt: return "bell.fill"
        case .awake: return "sun.max.fill"
        case .receive: return "tray.and.arrow.down.fill"
        }
    }

    var title: String {
        switch self {
        case .sharing: return "Turn on Nearby sharing"
        case .network: return "Set the PC's network to Private"
        case .together: return "Use the same Wi-Fi"
        case .prompt: return "Look in the PC's notifications"
        case .awake: return "Keep the PC awake and close by"
        case .receive: return "Open Receive files first"
        }
    }

    func detail(windows: Int) -> String {
        let eleven = windows == 11
        switch self {
        case .sharing: return eleven ? "Settings › System › Nearby sharing › Everyone nearby" : "Settings › System › Shared experiences › Everyone nearby"
        case .network: return eleven ? "Settings › Network & internet › Wi-Fi › your network › Private" : "Settings › Network & Internet › Wi-Fi › your network › Private"
        case .together: return "Same network on both, with Bluetooth on"
        case .prompt: return eleven ? "Click the clock at the bottom right, then Save" : "Open the action center at the bottom right, then Save"
        case .awake: return "Within about 10 metres (30 feet) of this Mac"
        case .receive: return "Bluetooth icon in the PC's taskbar › Receive a File"
        }
    }
}

extension DropModel {
    /// Opens the help and keeps the island open, since the next move is on the PC.
    func showGuide(_ trouble: DropTrouble) {
        let island = IslandModel.shared
        if guide == nil { guidePinnedIsland = !island.pinned }
        withAnimation(Motion.pick(Motion.morph)) { guide = trouble; island.pinned = true }
    }

    func closeGuide() {
        withAnimation(Motion.pick(Motion.morph)) {
            guide = nil
            if guidePinnedIsland { IslandModel.shared.pinned = false }
        }
        guidePinnedIsland = false
    }

    /// Done on the PC: retry the send that failed, or look again.
    func tryAfterGuide() {
        closeGuide()
        if let t = transfers.first(where: { $0.trouble != nil }) { retry(t); return }
        if discovering { rescan() } else {
            beginDiscovery()
            DispatchQueue.main.asyncAfter(deadline: .now() + 20) { DropModel.shared.endDiscovery() }
        }
    }
}

struct DropGuide: View {
    let trouble: DropTrouble
    @AppStorage("dropGuideWindows") private var windows = 11

    var body: some View {
        let m = DropModel.shared
        VStack(alignment: .leading, spacing: Space.s) {
            HStack(spacing: Space.s) {
                Text(trouble.title).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                Spacer(minLength: 4)
                WindowsPicker(windows: $windows)
                Button { m.closeGuide() } label: { Image(systemName: "xmark").font(.system(size: 9.5, weight: .bold)) }
                    .buttonStyle(IconButtonStyle(size: 24, filled: true)).help("Close").accessibilityLabel("Close help")
            }
            .frame(height: 26)
            VStack(alignment: .leading, spacing: 6) {
                ForEach(Array(trouble.steps.enumerated()), id: \.element) { i, step in
                    StepRow(number: i + 1, step: step, windows: windows, likely: i == 0 && trouble != .setup)
                }
            }
            HStack(spacing: Space.s) {
                if trouble.steps.contains(.network) {
                    Text("Use Private only on Wi-Fi you trust, like home or work.")
                        .font(.system(size: 11)).foregroundStyle(Ink.tertiary).lineLimit(1)
                }
                Spacer(minLength: 4)
                if !m.transfers.contains(where: { $0.active }) {
                    Button(m.transfers.contains { $0.trouble != nil } ? "Try Again" : "Look Again") { m.tryAfterGuide() }
                        .buttonStyle(ChipButtonStyle(prominent: true))
                }
            }
            .frame(height: 26)
        }
    }

    private struct StepRow: View {
        let number: Int
        let step: DropStep
        let windows: Int
        let likely: Bool
        var body: some View {
            HStack(spacing: Space.m) {
                Image(systemName: step.symbol).font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(likely ? Color.black : Ink.primary)
                    .frame(width: 30, height: 30).background(Circle().fill(likely ? Ink.drop : Ink.fill))
                VStack(alignment: .leading, spacing: 1) {
                    HStack(spacing: 6) {
                        Text(step.title).font(.system(size: 12, weight: .semibold))
                        if likely { Text("Try this first").font(.system(size: 10, weight: .semibold)).foregroundStyle(Ink.drop) }
                    }
                    Text(step.detail(windows: windows)).font(.system(size: 11)).foregroundStyle(Ink.secondary)
                        .lineLimit(1).minimumScaleFactor(0.85).contentTransition(.opacity)
                }
                Spacer(minLength: 0)
            }
            .frame(height: 36)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel("Step \(number). \(step.title). \(step.detail(windows: windows))")
        }
    }
}

private struct WindowsPicker: View {
    @Binding var windows: Int
    @Namespace private var ns
    var body: some View {
        HStack(spacing: 2) {
            ForEach([11, 10], id: \.self) { v in
                Button { withAnimation(Motion.pick(Motion.snappy)) { windows = v } } label: {
                    Text("Windows \(String(v))").font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(windows == v ? Ink.primary : Ink.tertiary)
                        .padding(.horizontal, 8).frame(height: 20)
                        .background { if windows == v { Capsule().fill(Color.white.opacity(0.16)).matchedGeometryEffect(id: "windows", in: ns) } }
                        .contentShape(Capsule())
                }
                .buttonStyle(PressScaleStyle())
                .accessibilityAddTraits(windows == v ? .isSelected : [])
            }
        }
        .padding(2).background(Capsule().fill(Ink.fill))
    }
}

/// The same steps for Settings › Drop.
struct DropSetupSection: View {
    @AppStorage("dropGuideWindows") private var windows = 11
    var body: some View {
        Section {
            Picker("This PC runs", selection: $windows) {
                Text("Windows 11").tag(11); Text("Windows 10").tag(10)
            }.pickerStyle(.segmented)
            ForEach(DropTrouble.setup.steps) { step in
                Label {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(step.title)
                        Text(step.detail(windows: windows)).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
                    }
                } icon: { Image(systemName: step.symbol) }
            }
        } header: { Text("Get your PC ready") } footer: {
            Text("Then drag files onto the island, drop them on Drop and pick the PC. Use Private only on Wi-Fi you trust, like home or work: on a Public network Windows hides the PC. Needs Windows 10 (1803 or later) or Windows 11. In Finder you can also right-click files › Services › Send with Veylit Drop.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}
