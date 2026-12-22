// Floating notes. What you write is kept on this Mac first, then saved to the
// Notes app if you connect it. Veylit only rewrites a note when it can carry
// everything in it: anything else opens in Notes instead.

import AppKit
import Observation

// MARK: - What a note holds

struct NotePiece: Equatable {
    var text = ""
    var bold = false, italic = false, underline = false
    var image: Data?
}

struct NoteLine: Equatable {
    /// 0 body, 1 title, 2 heading, 3 subheading
    var head = 0
    var pieces: [NotePiece] = []
    var text: String { pieces.map(\.text).joined() }
}

/// Reads and writes the simple HTML the Notes app uses.
enum NoteHTML {
    static func write(_ lines: [NoteLine]) -> String {
        lines.map { line in
            var s = line.pieces.map { p -> String in
                if let d = p.image { return "<img src=\"data:image/\(d.first == 0xFF ? "jpeg" : "png");base64,\(d.base64EncodedString())\">" }
                var t = escape(p.text)
                if p.underline { t = "<u>\(t)</u>" }
                if p.italic { t = "<i>\(t)</i>" }
                if p.bold && line.head == 0 { t = "<b>\(t)</b>" }
                return t
            }.joined()
            if s.isEmpty { s = "<br>" }
            return line.head > 0 ? "<div><h\(line.head)>\(s)</h\(line.head)></div>" : "<div>\(s)</div>"
        }.joined(separator: "\n")
    }

    private static func escape(_ s: String) -> String {
        var t = s.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\t", with: "&nbsp;&nbsp;&nbsp;&nbsp;").replacingOccurrences(of: "  ", with: "&nbsp; ").replacingOccurrences(of: "  ", with: "&nbsp; ")
        if t.hasPrefix(" ") { t = "&nbsp;" + t.dropFirst() }
        if t.hasSuffix(" ") { t = t.dropLast() + "&nbsp;" }
        return t
    }

    /// `whole` is false when the note has something this can't carry (lists, tables, colours, links…).
    static func read(_ html: String) -> (lines: [NoteLine], whole: Bool) {
        var lines: [NoteLine] = [], line = NoteLine(), whole = true
        var b = 0, i = 0, u = 0, spans: [Int] = []
        func flush() { lines.append(line); line = NoteLine() }
        let scan = Scanner(string: html); scan.charactersToBeSkipped = nil
        while !scan.isAtEnd {
            if let raw = scan.scanUpToString("<") {
                let t = unescape(raw.replacingOccurrences(of: "\n", with: ""))
                if !t.isEmpty { line.pieces.append(NotePiece(text: t, bold: b > 0, italic: i > 0, underline: u > 0)) }
            }
            guard scan.scanString("<") != nil else { continue }
            let tag = scan.scanUpToString(">") ?? ""; _ = scan.scanString(">")
            let close = tag.hasPrefix("/"), body = close ? String(tag.dropFirst()) : tag
            let name = body.prefix { $0.isLetter || $0.isNumber }.lowercased()
            let extra = body.dropFirst(name.count).trimmingCharacters(in: CharacterSet(charactersIn: " /"))
            switch name {
            case "b", "strong": b = max(0, b + (close ? -1 : 1))
            case "i", "em": i = max(0, i + (close ? -1 : 1))
            case "u": u = max(0, u + (close ? -1 : 1))
            case "br": flush()
            case "div", "p", "h1", "h2", "h3":
                if !line.pieces.isEmpty { flush() }
                if !close {
                    if name.hasPrefix("h") { line.head = Int(name.dropFirst()) ?? 0 }
                    if !extra.isEmpty { whole = false }
                } else { line.head = 0 }
            case "span", "font":
                if close { if let was = spans.popLast(), was > 0 { b -= 1 }; break }
                // Notes marks titles by size. Any other styling would be lost.
                if extra.isEmpty { spans.append(0) }
                else if extra.contains("font-size: 24px"), !extra.contains("color"), !extra.contains("family") { line.head = 1; spans.append(0) }
                else if extra.contains("font-size: 18px"), !extra.contains("color"), !extra.contains("family") { line.head = 2; spans.append(0) }
                else { whole = false; spans.append(0) }
            case "img":
                if let r = extra.range(of: "base64,"), let d = Data(base64Encoded: String(extra[r.upperBound...].prefix { $0 != "\"" }), options: .ignoreUnknownCharacters), NSImage(data: d) != nil {
                    line.pieces.append(NotePiece(image: d))
                } else { whole = false }
            case "li":
                whole = false
                if close { if !line.pieces.isEmpty { flush() } } else { line.pieces.append(NotePiece(text: "•  ")) }
            case "td", "th": whole = false; if close { line.pieces.append(NotePiece(text: "   ")) }
            case "tr": whole = false; if close, !line.pieces.isEmpty { flush() }
            default: whole = false
            }
        }
        if !line.pieces.isEmpty { flush() }
        // Joins neighbours that look the same, so a read and a write settle.
        for n in lines.indices {
            var out: [NotePiece] = []
            for var p in lines[n].pieces {
                if lines[n].head > 0 { p.bold = false }
                if let l = out.last, l.image == nil, p.image == nil, l.bold == p.bold, l.italic == p.italic, l.underline == p.underline { out[out.count - 1].text += p.text } else { out.append(p) }
            }
            lines[n].pieces = out
        }
        return (lines, whole)
    }

    private static func unescape(_ s: String) -> String {
        guard s.contains("&") || s.contains("\u{a0}") else { return s }
        var t = s
        for (a, b) in [("&nbsp;", " "), ("\u{a0}", " "), ("&lt;", "<"), ("&gt;", ">"), ("&quot;", "\""), ("&#39;", "'"), ("&apos;", "'"), ("&amp;", "&")] { t = t.replacingOccurrences(of: a, with: b) }
        return t
    }

    static func images(_ lines: [NoteLine]) -> Int { lines.reduce(0) { $0 + $1.pieces.filter { $0.image != nil }.count } }
    static func plain(_ lines: [NoteLine]) -> String { lines.map(\.text).joined(separator: "\n") }
    static func blank(_ lines: [NoteLine]) -> Bool { images(lines) == 0 && plain(lines).allSatisfy(\.isWhitespace) }
}

// MARK: - Talking to the Notes app

enum AppleNotes {
    struct Row: Codable, Identifiable, Equatable { let id: String, name: String, date: Double }
    struct Opened: Codable { let body: String, attachments: Int, shared: Bool, locked: Bool }
    struct Saved: Codable { var id: String?, body: String?, changed: Bool?, gone: Bool? }
    enum Failure: Error { case refused, failed }

    /// Runs outside Veylit, so a slow answer or an unanswered permission question never freezes the app.
    static func ask<T: Decodable>(_ args: [String], as: T.Type) async throws -> T {
        await wake()
        return try await Task.detached(priority: .userInitiated) {
            let p = Process(), out = Pipe(), err = Pipe()
            p.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            p.arguments = ["-l", "JavaScript", "-e", script] + args
            p.standardOutput = out; p.standardError = err
            do { try p.run() } catch { throw Failure.failed }
            let data = out.fileHandleForReading.readDataToEndOfFile()
            let problem = String(decoding: err.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            p.waitUntilExit()
            if problem.contains("-1743") { throw Failure.refused }
            guard p.terminationStatus == 0, let r = try? JSONDecoder().decode(T.self, from: data) else { throw Failure.failed }
            return r
        }.value
    }

    static var running: Bool { !NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.Notes").isEmpty }

    /// Starts Notes hidden, so its window doesn't jump in front.
    private static func wake() async {
        guard !running, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.Notes") else { return }
        let c = NSWorkspace.OpenConfiguration(); c.activates = false; c.hides = true; c.addsToRecentItems = false
        _ = try? await NSWorkspace.shared.openApplication(at: url, configuration: c)
        try? await Task.sleep(for: .seconds(1))
    }

    private static let script = """
    ObjC.import('Foundation')
    const read = p => ObjC.unwrap($.NSString.stringWithContentsOfFileEncodingError(p, 4, null))
    // The shape and words of a note, without the picture data, to tell if it changed.
    const sign = h => (h || '').replace(/<(\\/?\\w+)[^>]*>/g, '<$1>').replace(/\\s+/g, '')
    const bins = ['Recently Deleted', 'Récemment supprimés', 'Suppressions récentes', 'Zuletzt gelöscht', 'Eliminados', 'Eliminado', 'Eliminati di recente', 'Apagadas', 'Recent verwijderd', '最近削除した項目', '最近删除', '최근 삭제된 항목']
    const binned = n => { try { return bins.includes(n.container().name()) } catch (e) { return false } }
    function run(a) {
      const N = Application('Notes')
      if (a[0] == 'list') {
        const n = N.notes, ids = n.id(), names = n.name(), dates = n.modificationDate(), skip = new Set()
        for (const f of N.folders()) if (bins.includes(f.name())) for (const i of f.notes.id()) skip.add(i)
        return JSON.stringify(ids.map((id, i) => ({ id, name: names[i] || '', date: dates[i] ? dates[i].getTime() / 1000 : 0 })).filter(r => !skip.has(r.id)))
      }
      if (a[0] == 'show') { N.activate(); N.notes.byId(a[1]).show(); return '{}' }
      if (a[0] == 'read') {
        const n = N.notes.byId(a[1]), locked = n.passwordProtected()
        return JSON.stringify({ body: locked ? '' : n.body(), attachments: n.attachments.length, shared: n.shared(), locked })
      }
      const html = read(a[2])
      if (a[1]) {
        const n = N.notes.byId(a[1])
        let now; try { now = n.body() } catch (e) { if (String(e).includes('-1743')) throw e; return JSON.stringify({ gone: true }) }
        if (binned(n)) return JSON.stringify({ gone: true })
        if (sign(now) != sign(read(a[3]))) return JSON.stringify({ changed: true })
        n.body = html
        return JSON.stringify({ id: a[1], body: n.body() })
      }
      const n = N.Note({ body: html })
      N.defaultAccount.defaultFolder.notes.push(n)
      return JSON.stringify({ id: n.id(), body: n.body() })
    }
    """
}

// MARK: - Model

struct NoteDoc: Codable, Identifiable, Equatable {
    var id = UUID()
    var notesID: String?
    var html = ""
    /// The note as the Notes app last had it, to spot changes made there.
    var theirs: String?
    var edited = Date()
    var dirty = false
    var viewOnly = false
    var lines: [NoteLine] { NoteHTML.read(html).lines }
    var title: String { lines.lazy.map { $0.text.trimmingCharacters(in: .whitespaces) }.first { !$0.isEmpty } ?? (NoteHTML.blank(lines) ? "New note" : "Picture") }
}

@MainActor @Observable
final class NotesModel {
    static let shared = NotesModel()
    enum State: Equatable { case idle, saving, saved, refused, failed, changed, gone }

    /// The open note first, then any not yet in the Notes app.
    private(set) var docs: [NoteDoc] = [NoteDoc()]
    private(set) var state: State = .idle
    private(set) var rows: [AppleNotes.Row] = []
    private(set) var loading = false
    private(set) var connected = P.bool("notesConnected", false)
    var asked = P.bool("notesAsked", false) { didSet { P.set(asked, "notesAsked") } }
    var search = ""
    var sidebar = false { didSet { if sidebar { Task { await refresh() } } } }
    var refused: Bool { state == .refused }

    /// Puts the open note into the window, and reads it back out.
    @ObservationIgnored var show: (([NoteLine], Bool) -> Void)?
    @ObservationIgnored var take: (() -> [NoteLine]?)?
    @ObservationIgnored private var mine = P.defaults.dictionary(forKey: "notesMine") as? [String: Int] ?? [:]
    @ObservationIgnored private var typing: Task<Void, Never>?
    @ObservationIgnored private var pushing = false
    @ObservationIgnored private var opening = 0

    var current: NoteDoc { docs[0] }
    /// Notes that exist only in Veylit so far.
    var local: [NoteDoc] { docs.dropFirst().filter { $0.notesID == nil }.sorted { $0.edited > $1.edited } }
    var found: [AppleNotes.Row] {
        let q = search.trimmingCharacters(in: .whitespaces)
        return Array((q.isEmpty ? rows : rows.filter { $0.name.localizedCaseInsensitiveContains(q) }).prefix(80))
    }

    /// Tests keep theirs somewhere temporary.
    nonisolated(unsafe) static var testFolder: URL?
    static var folder: URL {
        if let testFolder { return testFolder }
        let u = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Veylit/Notes", isDirectory: true)
        try? FileManager.default.createDirectory(at: u, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        return u
    }

    init() {
        if let d = try? Data(contentsOf: Self.folder.appendingPathComponent("notes.json")), let l = try? JSONDecoder().decode([NoteDoc].self, from: d), !l.isEmpty { docs = l }
        else if !Activities.shared.note.isEmpty {
            // The one note that used to live in the notch comes along.
            docs[0].html = NoteHTML.write(Self.lines(Activities.shared.note)); docs[0].dirty = true
        }
    }

    static func lines(_ text: String) -> [NoteLine] {
        text.components(separatedBy: "\n").enumerated().map { NoteLine(head: $0.offset == 0 ? 1 : 0, pieces: $0.element.isEmpty ? [] : [NotePiece(text: $0.element)]) }
    }

    private func save() {
        if let d = try? JSONEncoder().encode(docs) { try? d.write(to: Self.folder.appendingPathComponent("notes.json"), options: [.atomic]) }
    }

    // MARK: writing

    /// Called on every keystroke; the work waits for a pause.
    func typed() {
        typing?.cancel()
        typing = Task { try? await Task.sleep(for: .seconds(0.5)); guard !Task.isCancelled else { return }
            commit(); try? await Task.sleep(for: .seconds(1.5)); guard !Task.isCancelled else { return }
            await push() }
    }

    func commit() {
        guard !current.viewOnly, let lines = take?() else { return }
        let html = NoteHTML.write(lines)
        guard html != current.html else { return }
        docs[0].html = html; docs[0].edited = Date(); docs[0].dirty = true
        if state != .changed { state = .idle }
        Activities.shared.note = NoteHTML.plain(lines)
        save()
    }

    /// The window closed.
    func finish() { typing?.cancel(); commit(); Task { await push() } }

    private func open(_ doc: NoteDoc) {
        typing?.cancel(); commit(); opening += 1
        docs.removeAll { $0.id == doc.id || (!$0.dirty && $0.notesID != nil) || NoteHTML.blank($0.lines) }
        docs.insert(doc, at: 0)
        state = doc.notesID != nil && !doc.dirty ? .saved : .idle
        Activities.shared.note = NoteHTML.plain(doc.lines)
        save()
        show?(doc.lines, doc.viewOnly)
        Task { await push() }
    }

    func new() { open(NoteDoc()) }
    func open(local id: UUID) { if let d = docs.first(where: { $0.id == id }) { open(d) } }
    func delete(local id: UUID) { guard id != current.id else { return }; docs.removeAll { $0.id == id }; save() }

    /// From Shortcuts: adds a line to the open note.
    func add(_ text: String) {
        commit()
        if current.viewOnly { new() }
        var lines = current.html.isEmpty ? [] : current.lines
        if lines.isEmpty { lines = Self.lines(text) } else { lines += Self.lines(text).map { NoteLine(pieces: $0.pieces) } }
        docs[0].html = NoteHTML.write(lines); docs[0].dirty = true; docs[0].edited = Date(); save()
        Activities.shared.note = NoteHTML.plain(lines)
        show?(lines, false)
        NoteWindow.shared.show(resume: true)
        Task { await push() }
    }

    // MARK: the Notes app

    func connect() { asked = true; connected = true; P.set(true, "notesConnected"); state = .idle; Task { await push(); await refresh() } }
    func disconnect() { connected = false; P.set(false, "notesConnected"); rows = []; state = .idle }
    func openPermission() { NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Automation")!) }

    private func fail(_ e: Error) { state = (e as? AppleNotes.Failure) == .refused ? .refused : .failed }

    func refresh() async {
        guard connected, !loading else { return }
        loading = true; defer { loading = false }
        do { rows = try await AppleNotes.ask(["list"], as: [AppleNotes.Row].self).sorted { $0.date > $1.date } } catch { fail(error) }
    }

    /// Notes whose contents Veylit can carry whole. Pictures are only rewritten in notes it made itself.
    private func fetch(_ id: String) async throws -> NoteDoc {
        let o = try await AppleNotes.ask(["read", id], as: AppleNotes.Opened.self)
        let r = NoteHTML.read(o.body), pictures = NoteHTML.images(r.lines)
        let whole = r.whole && !o.shared && !o.locked && o.attachments == pictures && (pictures == 0 || mine[id] == pictures)
        return NoteDoc(notesID: id, html: NoteHTML.write(o.locked ? Self.lines("This note is locked") : r.lines), theirs: o.body, viewOnly: !whole)
    }

    func open(_ row: AppleNotes.Row) async {
        if row.id == current.notesID { return }
        if let d = docs.first(where: { $0.notesID == row.id && $0.dirty }) { open(d); return }
        opening += 1; let ticket = opening
        do { let d = try await fetch(row.id); if ticket == opening { open(d) } } catch { fail(error) }
    }

    /// Picks up edits made on another device, if nothing here is waiting.
    func catchUp() async {
        guard connected, AppleNotes.running, let id = current.notesID, !current.dirty else { return }
        let doc = current
        guard let fresh = try? await fetch(id), current == doc, fresh.html != doc.html, take.map({ $0() }).flatMap({ $0 }).map(NoteHTML.write) == doc.html else { return }
        docs[0] = fresh; save(); show?(fresh.lines, fresh.viewOnly)
    }

    func push() async {
        guard connected, !pushing else { return }
        pushing = true; defer { pushing = false }
        while let doc = docs.first(where: { $0.dirty && !$0.viewOnly && !NoteHTML.blank($0.lines) && !(state == .changed && $0.id == current.id) }) {
            if doc.id == current.id { state = .saving }
            let out = Self.folder.appendingPathComponent("out.html"), was = Self.folder.appendingPathComponent("was.html")
            defer { try? FileManager.default.removeItem(at: out); try? FileManager.default.removeItem(at: was) }
            do {
                try Data(doc.html.utf8).write(to: out); try Data((doc.theirs ?? "").utf8).write(to: was)
                let r = try await AppleNotes.ask(["save", doc.notesID ?? "", out.path, was.path], as: AppleNotes.Saved.self)
                guard let i = docs.firstIndex(where: { $0.id == doc.id }) else { continue }
                if r.gone == true {
                    // Deleted in Notes meanwhile: your words come back as a new note.
                    docs[i].notesID = nil; docs[i].theirs = nil; save(); continue
                }
                if r.changed == true {
                    if i == 0 { state = .changed; save(); continue }
                    docs[i].notesID = nil; docs[i].theirs = nil; save(); continue
                }
                guard let id = r.id else { state = .failed; return }
                docs[i].notesID = id; docs[i].theirs = r.body
                if docs[i].html == doc.html { docs[i].dirty = false }
                mine[id] = NoteHTML.images(doc.lines); P.set(mine, "notesMine")
                if i == 0, !docs[i].dirty { state = .saved }
                docs = docs.enumerated().filter { $0.offset == 0 || $0.element.dirty }.map(\.element)
                save()
            } catch { fail(error); return }
        }
    }

    // The same note changed in both places: you choose.
    func keepMine() { docs[0].notesID = nil; docs[0].theirs = nil; docs[0].dirty = true; state = .idle; save(); Task { await push(); await refresh() } }
    func useTheirs() async {
        guard let id = current.notesID else { return }
        let was = current.id
        do { let d = try await fetch(id); guard current.id == was else { return }; docs[0] = d; state = .saved; save(); show?(d.lines, d.viewOnly) } catch { fail(error) }
    }
    func retry() { state = .idle; Task { await push(); if sidebar { await refresh() } } }
    func showInNotes() {
        guard let id = current.notesID else { return }
        NoteWindow.shared.hide()
        Task { do { _ = try await AppleNotes.ask(["show", id], as: [String: String].self) } catch { fail(error) } }
    }
}
