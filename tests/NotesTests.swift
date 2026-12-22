// Floating notes: what you write must come back the same after a trip through
// Apple Notes' HTML, and notes Veylit can't carry whole must not be editable.
// Never talks to the Notes app. Uses its own temporary folder.

import AppKit
import Foundation

setvbuf(stdout, nil, _IONBF, 0)
var failures = 0
func check(_ ok: Bool, _ what: String) { print(ok ? "  ok  \(what)" : "FAIL  \(what)"); if !ok { failures += 1 } }

MainActor.assumeIsolated {
let folder = FileManager.default.temporaryDirectory.appendingPathComponent("veylit-notes-\(UUID().uuidString)")
try! FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
NotesModel.testFolder = folder
for k in ["quickNote", "notesMine", "notesConnected", "notesAsked"] { UserDefaults.standard.removeObject(forKey: k) }
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 12, pixelsHigh: 8, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
let png = rep.representation(using: .png, properties: [:])!

print("To Notes and back")
let doc = [
    NoteLine(head: 1, pieces: [.init(text: "Trip & <plan>")]),
    NoteLine(pieces: [.init(text: "Pack "), .init(text: "warm", bold: true), .init(text: " and "), .init(text: "light", italic: true, underline: true)]),
    NoteLine(),
    NoteLine(pieces: [.init(image: png)]),
    NoteLine(pieces: [.init(text: "a  b   c ")]),
    NoteLine(pieces: [.init(text: "&amp; \"quotes\" 日本 🎉")]),
]
let html = NoteHTML.write(doc), back = NoteHTML.read(html)
check(back.lines == doc, "words, styles, blank lines, spaces and pictures all survive")
check(back.whole, "and the note counts as fully understood")
check(NoteHTML.write(back.lines) == html, "a second trip changes nothing")

print("What Notes itself writes")
let real = NoteHTML.read("<div><b><span style=\"font-size: 24px\">Shopping</span></b></div>\n<div><br></div>\n<div>Milk</div>\n<div><b>Eggs</b> x6</div>\n")
check(real.whole && real.lines.map(\.text) == ["Shopping", "", "Milk", "Eggs x6"], "a plain note reads line by line")
check(real.lines.first?.head == 1, "its title stays a title")
let h1 = NoteHTML.read("<div><h1>Title</h1></div>\n<div>Body</div>")
check(h1.whole && h1.lines.map(\.head) == [1, 0], "a heading note keeps its title and body")

print("Never risk what can't be carried")
for (what, s) in [("lists and checklists", "<ul><li>One</li><li>Two</li></ul>"), ("tables", "<div><object><table><tr><td>1</td></tr></table></object></div>"),
                  ("links", "<div><a href=\"https://x.com\">x</a></div>"), ("coloured text", "<div><span style=\"color: #ff0000\">x</span></div>"),
                  ("struck text", "<div><strike>x</strike></div>"), ("fonts", "<div><tt>code</tt></div>"), ("an unreadable picture", "<div><img src=\"cid:1\"></div>")] {
    check(!NoteHTML.read(s).whole, "\(what): open in Notes instead")
}
check(NoteHTML.read("<ul><li>One</li><li>Two</li></ul>").lines.map(\.text) == ["•  One", "•  Two"], "a list is still readable")

print("Through the editor")
let t = NoteWindow.shared.text
t.load(doc, viewOnly: false)
check(t.lines == doc, "loading and reading the editor changes nothing")
t.load([], viewOnly: false)
t.insertText("Groceries", replacementRange: t.selectedRange())
t.insertNewline(nil)
t.insertText("milk", replacementRange: t.selectedRange())
check(t.lines.map(\.head) == [1, 0] && t.lines.map(\.text) == ["Groceries", "milk"], "the first line is the title, the next is body")
t.toggle(.bold); t.insertText(" now", replacementRange: t.selectedRange())
check(t.lines[1].pieces.last == NotePiece(text: " now", bold: true), "bold applies to what you type next")
t.setSelectedRange((t.string as NSString).range(of: "milk")); t.toggle(.italic)
check(t.lines[1].pieces.first == NotePiece(text: "milk", italic: true), "italic applies to the selection")
t.setSelectedRange(NSRange(location: t.string.utf16.count, length: 0))
t.insert(images: [png])
check(NoteHTML.images(t.lines) == 1, "a pasted picture lands in the note")
check(NoteHTML.read(NoteHTML.write(t.lines)).lines == t.lines, "and the whole note still survives the trip")
t.load([], viewOnly: false); t.insert(plain: "One\r\nTwo\nThree")
check(t.lines.map(\.text) == ["One", "Two", "Three"] && t.lines.map(\.head) == [1, 0, 0], "pasted text keeps its lines")
t.load(doc, viewOnly: true); t.insert(images: [png]); t.toggle(.bold)
check(t.lines == doc && !t.isEditable, "a view-only note can't be changed")

print("Keeping notes on this Mac")
let m = NotesModel.shared
t.load([], viewOnly: false)
m.show = { t.load($0, viewOnly: $1) }; m.take = { t.lines }
m.new(); t.insert(plain: "First\nbody"); m.commit()
let first = m.current.id
m.new()
check(m.local.map(\.title) == ["First"], "starting a new note keeps the last one")
m.new(); m.new()
check(m.docs.count == 2, "empty notes don't pile up")
t.insert(plain: "Second"); m.open(local: first)
check(m.current.title == "First" && t.string == "First\nbody" && m.local.map(\.title) == ["Second"], "switching saves what you were typing")
let saved = try! JSONDecoder().decode([NoteDoc].self, from: Data(contentsOf: folder.appendingPathComponent("notes.json")))
check(saved.map(\.title) == ["First", "Second"], "both are on disk")
m.add("extra")
check(m.current.lines.map(\.text) == ["First", "body", "extra"], "Shortcuts adds a line")
NoteWindow.shared.hide()

print("Deleting a copy")
let clips = folder.appendingPathComponent("clips")
try! FileManager.default.createDirectory(at: clips, withIntermediateDirectories: true)
ClipboardModel.testFolder = clips
try! png.write(to: clips.appendingPathComponent("p.png"))
let now = Date()
try! JSONEncoder().encode([ClipItem(kind: .text, text: "new", date: now), ClipItem(kind: .image, text: "Image", imageFile: "p.png", date: now.addingTimeInterval(-60)), ClipItem(kind: .text, text: "old", date: now.addingTimeInterval(-120))])
    .write(to: clips.appendingPathComponent("history.json"))
let c = ClipboardModel.shared
c.load(); check(c.items.count == 3, "history loads")
c.selection = 1; c.delete(c.filtered[1])
check(c.items.map(\.text) == ["new", "old"] && FileManager.default.fileExists(atPath: clips.path + "/p.png"), "deleted, but its picture waits")
c.undoDelete()
check(c.items.map(\.text) == ["new", "Image", "old"] && c.selection == 1 && c.deleted == nil, "undo puts it back in its place")
c.delete(c.filtered[1]); c.forgetDeleted()
check(!FileManager.default.fileExists(atPath: clips.path + "/p.png"), "once the window closes, the picture is gone too")
c.items = [ClipItem(kind: .text, text: "Un CAFÉ noir", date: now), ClipItem(kind: .link, text: "https://apple.com", date: now.addingTimeInterval(-5)), ClipItem(kind: .text, text: "", date: now.addingTimeInterval(-9))]
c.query = "cafe"; check(c.filtered.map(\.text) == ["Un CAFÉ noir"], "search ignores capitals and accents")
c.query = "zebra"; check(c.filtered.isEmpty, "nothing found")
c.items.insert(ClipItem(kind: .text, text: "Zebra", date: now), at: 0); check(c.filtered.count == 1, "a new copy shows up in a search already on screen")
c.query = ""; c.filter = .links; check(c.filtered.count == 1, "links only"); c.filter = .all; check(c.filtered.count == 4, "everything again")
c.items[2].pinned = true; check(c.filtered.first?.pinned == true, "pinning moves it to the top at once")

print("Link previews")
let L = LinkPreview.of
check(L("https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=1m30s") == .youtube(id: "dQw4w9WgXcQ", start: 90), "YouTube with a start time")
check(L("https://youtu.be/dQw4w9WgXcQ?si=AbCdEfGhIjKlMnOp1234") == .youtube(id: "dQw4w9WgXcQ", start: 0), "short YouTube link")
check(L("https://m.youtube.com/shorts/dQw4w9WgXcQ") == .youtube(id: "dQw4w9WgXcQ", start: 0), "YouTube Short")
if case .site = L("https://www.youtube.com/watch?v=');alert(1)//") { check(true, "a bad video id never reaches the player") } else { check(false, "a bad video id never reaches the player") }
if case .site = L("https://notyoutube.com/watch?v=dQw4w9WgXcQ") { check(true, "lookalike site is just a site") } else { check(false, "lookalike site is just a site") }
check(L("https://vimeo.com/76979871") == .vimeo(id: "76979871"), "Vimeo")
check(L("http://apple.com/mac") == .site(URL(string: "https://apple.com/mac")!), "visits use https")
check(L("https://a.com/b.MP4") == .video(URL(string: "https://a.com/b.MP4")!) && L("https://a.com/b.png") == .picture(URL(string: "https://a.com/b.png")!), "video and picture files")
check(L("mailto:a@b.com") == .none && L("file:///etc/hosts") == .none && L("javascript:alert(1)") == .none, "only web links load")
for u in ["https://a.com/reset-password?x=1", "https://a.com/invite/abc", "https://a.com/u?token=1", "https://a.com/unsubscribe", "https://a.com/x/9f8e7d6c5b4a39281706abcd", "http://localhost:3000", "http://192.168.1.1/", "https://u:p@a.com", "https://zoom.us/j/1?pwd=1", "https://login.a.com/", "http://printer.local", "https://docs.google.com/document/d/1AbCdEfGhIjKlMnOpQrStUv/edit"] {
    check(LinkPreview.looksPrivate(u), "waits for a click: \(u)")
}
for u in ["https://apple.com", "https://www.tryveylit.com/", "https://en.wikipedia.org/wiki/MacBook_Pro", "https://github.com/code-savan/veylit", "https://youtu.be/dQw4w9WgXcQ?si=AbCdEfGhIjKlMnOp1234", "https://www.nytimes.com/2026/12/01/technology/a-long-story-about-computers.html"] {
    check(!LinkPreview.looksPrivate(u), "loads by itself: \(u)")
}
check(TextLook.isCode("let a = 1;\nlet b = 2;") && TextLook.isCode("{\"a\": 1}") && !TextLook.isCode("Import duties are high.\nLet me know.") && !TextLook.isCode("git gud"), "code is told apart from writing")
try? FileManager.default.removeItem(at: folder)
}
print(failures == 0 ? "All notes tests passed" : "\(failures) failed"); exit(failures == 0 ? 0 : 1)
