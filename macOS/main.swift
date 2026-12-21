// Battery Control: porcentagem de teclados, mouses e fones na barra de menus do macOS.
// Instalar: bash instalar.sh   (macOS 13 ou mais novo)
import AppKit
import Combine
import IOKit
import IOKit.hid
import ServiceManagement
import SwiftUI

// MARK: - Dados

enum Kind {
    case keyboard, mouse, trackpad, headphones, airpods, speaker, gamepad, phone, other

    var symbol: String {
        switch self {
        case .keyboard: return "keyboard"
        case .mouse: return "computermouse"
        case .trackpad: return "rectangle.and.hand.point.up.left"
        case .headphones: return "headphones"
        case .airpods: return "airpods"
        case .speaker: return "hifispeaker"
        case .gamepad: return "gamecontroller"
        case .phone: return "iphone"
        case .other: return "dot.radiowaves.left.and.right"
        }
    }

    // O tipo informado pelo aparelho vem primeiro; o nome e so um palpite de reserva.
    static func guess(type: String, name: String, usage: Int?) -> Kind {
        let t = type.lowercased(), n = name.lowercased()
        if n.contains("airpods") { return .airpods }
        if t.contains("keyboard") { return .keyboard }
        if t.contains("trackpad") || n.contains("trackpad") { return .trackpad }
        if t.contains("mouse") { return .mouse }
        if t.contains("speaker") { return .speaker }
        if t.contains("head") { return .headphones }
        if t.contains("game") { return .gamepad }
        if t.contains("phone") { return .phone }
        if usage == 6 { return .keyboard }
        if usage == 2 { return .mouse }
        if n.contains("keyboard") || n.contains("teclado") || n.contains("ajazz") { return .keyboard }
        if n.contains("mouse") { return .mouse }
        if n.contains("buds") || n.contains("fone") { return .headphones }
        return .other
    }
}

struct Device: Identifiable, Equatable {
    let id: String
    let name: String
    let kind: Kind
    let percent: Int
    let detail: String // "E 80%  D 75%  Estojo 60%", quando o fone separa os lados
    var charging = false
    var stale = false // ultima leitura conhecida, aparelho dormindo
}

enum Reader {
    // Duas fontes do proprio macOS: o relatorio de Bluetooth e o registro de dispositivos.
    static func devices() -> [Device] {
        let usages = hidUsages()
        var found: [Device] = []
        for (name, info) in connected() {
            func level(_ key: String) -> Int? { percent(info["device_batteryLevel" + key]) }
            let left = level("Left"), right = level("Right"), box = level("Case")
            guard let main = level("Main") ?? [left, right].compactMap({ $0 }).min() ?? box else { continue }
            var parts: [String] = []
            if let left { parts.append("E \(left)%") }
            if let right { parts.append("D \(right)%") }
            if let box { parts.append("Estojo \(box)%") }
            let type = info["device_minorType"] as? String ?? ""
            let m816 = name == "BT5.1 Mouse" // nome que o M816 usa no Bluetooth
            found.append(Device(id: key(info["device_address"] as? String ?? name), name: m816 ? Redragon.name : name,
                                kind: m816 ? .mouse : Kind.guess(type: type, name: name, usage: usages[name]),
                                percent: main, detail: m816 ? "Bluetooth" : parts.joined(separator: "  ")))
        }
        // Teclado, mouse e trackpad da Apple podem aparecer so aqui (inclusive no cabo).
        for p in registry("AppleDeviceManagementHIDEventService") {
            guard let value = p["BatteryPercent"] as? Int, (0...100).contains(value) else { continue }
            let name = p["Product"] as? String ?? "Dispositivo"
            let id = key(p["DeviceAddress"] as? String ?? p["SerialNumber"] as? String ?? name)
            if found.contains(where: { $0.id == id || $0.name == name }) { continue }
            found.append(Device(id: id, name: name,
                                kind: Kind.guess(type: "", name: name, usage: p["PrimaryUsage"] as? Int),
                                percent: value, detail: ""))
        }
        found.sort { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
        // O mouse da Redragon vem primeiro; no cabo ou no receptor ele vale mais que o Bluetooth.
        let onBluetooth = found.contains { $0.name == Redragon.name }
        if let mouse = Redragon.device(), !(mouse.stale && onBluetooth) {
            found.removeAll { $0.name == Redragon.name }
            found.insert(mouse, at: 0)
        } else if let i = found.firstIndex(where: { $0.name == Redragon.name }) {
            found.insert(found.remove(at: i), at: 0)
        }
        return found
    }

    static func connected() -> [(String, [String: Any])] {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/sbin/system_profiler")
        task.arguments = ["SPBluetoothDataType", "-json"]
        let pipe = Pipe()
        task.standardOutput = pipe
        task.standardError = FileHandle.nullDevice
        do { try task.run() } catch { return [] }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        guard let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let controllers = root["SPBluetoothDataType"] as? [[String: Any]] else { return [] }
        var list: [(String, [String: Any])] = []
        for controller in controllers {
            for entry in controller["device_connected"] as? [[String: Any]] ?? [] {
                for (name, info) in entry {
                    if let info = info as? [String: Any] { list.append((name, info)) }
                }
            }
        }
        return list
    }

    static func hidUsages() -> [String: Int] {
        var map: [String: Int] = [:]
        for p in registry("IOHIDDevice") {
            guard let name = p["Product"] as? String, (p["PrimaryUsagePage"] as? Int) == 1,
                  let usage = p["PrimaryUsage"] as? Int, map[name] == nil else { continue }
            map[name] = usage
        }
        return map
    }

    static func registry(_ className: String) -> [[String: Any]] {
        var iterator: io_iterator_t = 0
        guard IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching(className), &iterator) == KERN_SUCCESS else { return [] }
        defer { IOObjectRelease(iterator) }
        var list: [[String: Any]] = []
        while true {
            let service = IOIteratorNext(iterator)
            if service == 0 { break }
            var props: Unmanaged<CFMutableDictionary>?
            if IORegistryEntryCreateCFProperties(service, &props, kCFAllocatorDefault, 0) == KERN_SUCCESS,
               let dict = props?.takeRetainedValue() as? [String: Any] { list.append(dict) }
            IOObjectRelease(service)
        }
        return list
    }

    static func percent(_ value: Any?) -> Int? {
        let number = (value as? Int) ?? (value as? String).flatMap { Int($0.filter(\.isNumber)) }
        guard let number, (0...100).contains(number) else { return nil }
        return number
    }

    static func key(_ s: String) -> String { s.lowercased().filter { $0.isLetter || $0.isNumber } }

    // Sem enderecos nem numeros de serie: da para mandar para outra pessoa.
    static func diagnose() {
        print("macOS \(ProcessInfo.processInfo.operatingSystemVersionString)")
        print("-- Bluetooth conectado")
        for (name, info) in connected() {
            let battery = info.filter { $0.key.contains("battery") }.map { "\($0.key)=\($0.value)" }.sorted()
            print("\(name) | tipo=\(info["device_minorType"] ?? "?") | \(battery.isEmpty ? "nao informa bateria" : battery.joined(separator: " "))")
        }
        print("-- Teclados e mouses (todas as conexoes)")
        for p in registry("IOHIDDevice") where (p["PrimaryUsagePage"] as? Int ?? 0) == 1 || (p["PrimaryUsagePage"] as? Int ?? 0) >= 0xFF00 {
            print("\(p["Product"] ?? "?") | \(p["Transport"] ?? "?") | id=\(hex(p["VendorID"])):\(hex(p["ProductID"])) pagina=\(hex(p["PrimaryUsagePage"])) uso=\(hex(p["PrimaryUsage"])) in=\(p["MaxInputReportSize"] ?? "?") out=\(p["MaxOutputReportSize"] ?? "?")")
        }
        print("-- Redragon M816")
        Redragon.trace = []
        let all = devices()
        Redragon.trace?.forEach { print($0) }
        Redragon.trace = nil
        print("-- Resultado")
        if all.isEmpty { print("nenhuma bateria encontrada") }
        for d in all { print("\(d.name): \(d.percent)% \(d.detail)\(d.stale ? " (ultima leitura)" : "")") }
    }

    static func hex(_ value: Any?) -> String { (value as? Int).map { String(format: "%04X", $0) } ?? "?" }
}

// MARK: - Redragon M816 no cabo e no receptor 2.4 GHz

// O macOS nao sabe a bateria desse mouse fora do Bluetooth: perguntamos ao proprio mouse,
// com o mesmo pacote que o programa da Redragon usa (17 bytes, id 08, comando 04).
enum Redragon {
    static let name = "Redragon M816"
    static let vendor = 0x3554
    static let links: [(product: Int, link: String)] = [(0xF511, "Cabo"), (0xF5D5, "2.4 GHz")]
    static var trace: [String]? // so no --diag

    final class Box { var report: [UInt8]? }

    // nil quando nem o cabo nem o receptor estao ligados.
    static func device() -> Device? {
        let all = hidDevices()
        if all.isEmpty { note("M816: cabo e receptor nao conectados"); return nil }
        for (product, link) in links {
            let parts = all.filter { int($0, "ProductID") == product }
            if parts.isEmpty { continue }
            if let r = ask(parts, link: link) {
                UserDefaults.standard.set([Int(r[6]), Int(Date().timeIntervalSince1970)], forKey: "ultimaM816")
                let charging = r[7] == 1
                return Device(id: "redragonm816", name: name, kind: .mouse, percent: Int(r[6]),
                              detail: charging ? "\(link) · carregando" : link, charging: charging)
            }
            // Receptor ligado mas mouse sem responder: dormindo ou desligado. Mostra a ultima leitura, apagada.
            if let last = UserDefaults.standard.array(forKey: "ultimaM816") as? [Int], last.count == 2, (0...100).contains(last[0]) {
                let when = Date(timeIntervalSince1970: TimeInterval(last[1]))
                let time = DateFormatter.localizedString(from: when, dateStyle: .none, timeStyle: .short)
                return Device(id: "redragonm816", name: name, kind: .mouse, percent: last[0],
                              detail: "Dormindo · lido às \(time)", stale: true)
            }
        }
        return nil
    }

    static func hidDevices() -> [IOHIDDevice] {
        let match = IOServiceMatching("IOHIDDevice") as NSMutableDictionary
        match["VendorID"] = vendor
        var iterator: io_iterator_t = 0
        guard IOServiceGetMatchingServices(kIOMainPortDefault, match as CFDictionary, &iterator) == KERN_SUCCESS else { return [] }
        defer { IOObjectRelease(iterator) }
        var list: [IOHIDDevice] = []
        while true {
            let service = IOIteratorNext(iterator)
            if service == 0 { break }
            if let device = IOHIDDeviceCreate(kCFAllocatorDefault, service) { list.append(device) }
            IOObjectRelease(service)
        }
        return list
    }

    static func ask(_ parts: [IOHIDDevice], link: String) -> [UInt8]? {
        let wanted = parts.filter {
            (int($0, "PrimaryUsagePage") ?? 0) >= 0xFF00 && (int($0, "MaxInputReportSize") == 17 || int($0, "MaxOutputReportSize") == 17)
        }
        note("M816 \(link): \(parts.count) interfaces, \(wanted.count) do canal da Redragon")
        let box = Box()
        let context = Unmanaged.passUnretained(box).toOpaque()
        let loop = CFRunLoopGetCurrent()
        let mode = CFRunLoopMode.defaultMode.rawValue
        var opened: [(IOHIDDevice, UnsafeMutablePointer<UInt8>?)] = []
        defer {
            for (device, buffer) in opened {
                if let buffer { IOHIDDeviceRegisterInputReportCallback(device, buffer, 64, nil, nil) }
                IOHIDDeviceUnscheduleFromRunLoop(device, loop, mode)
                IOHIDDeviceClose(device, IOOptionBits(kIOHIDOptionsTypeNone))
                buffer?.deallocate()
            }
        }
        for device in wanted {
            let status = IOHIDDeviceOpen(device, IOOptionBits(kIOHIDOptionsTypeNone))
            if status != kIOReturnSuccess {
                note("  nao abriu: erro \(String(format: "%08X", UInt32(bitPattern: status)))")
                if status == Int32(bitPattern: 0xE00002E2) { _ = IOHIDRequestAccess(kIOHIDRequestTypeListenEvent) } // pede Monitoramento de Entrada
                continue
            }
            var buffer: UnsafeMutablePointer<UInt8>?
            if int(device, "MaxInputReportSize") == 17 {
                let b = UnsafeMutablePointer<UInt8>.allocate(capacity: 64)
                IOHIDDeviceRegisterInputReportCallback(device, b, 64, { context, _, _, _, id, report, length in
                    guard let context else { return }
                    let box = Unmanaged<Redragon.Box>.fromOpaque(context).takeUnretainedValue()
                    var bytes = Array(UnsafeBufferPointer(start: report, count: length))
                    if bytes.count == 16 { bytes.insert(UInt8(truncatingIfNeeded: id), at: 0) } // sem o id na frente
                    Redragon.note("  resposta: " + bytes.map { String(format: "%02X", $0) }.joined(separator: " "))
                    if box.report == nil, Redragon.valid(bytes) { box.report = bytes }
                }, context)
                buffer = b
            }
            IOHIDDeviceScheduleWithRunLoop(device, loop, mode)
            opened.append((device, buffer))
        }
        guard opened.contains(where: { $0.1 != nil }) else { return nil }

        var command = [UInt8](repeating: 0, count: 17)
        command[0] = 0x08; command[1] = 0x04; command[16] = checksum(command)
        for (device, _) in opened where int(device, "MaxOutputReportSize") == 17 {
            for _ in 0..<2 {
                let status = IOHIDDeviceSetReport(device, kIOHIDReportTypeOutput, CFIndex(command[0]), command, command.count)
                if status != kIOReturnSuccess { note("  envio falhou: erro \(String(format: "%08X", UInt32(bitPattern: status)))"); break }
                let deadline = Date().addingTimeInterval(0.8)
                while box.report == nil && Date() < deadline { _ = CFRunLoopRunInMode(.defaultMode, 0.05, true) }
                if let report = box.report { return report }
            }
        }
        note("  o mouse nao respondeu")
        return nil
    }

    // Resposta: [6] porcentagem, [7] 1 se carregando, [8..9] milivolts; [16] soma de verificacao.
    static func valid(_ b: [UInt8]) -> Bool {
        b.count >= 17 && b[0] == 0x08 && b[1] == 0x04 && b[2] == 0 && b[16] == checksum(b) && b[6] <= 100 && (b[6] > 0 || b[8] > 0)
    }

    static func checksum(_ b: [UInt8]) -> UInt8 {
        UInt8(truncatingIfNeeded: 0x55 - b.prefix(16).reduce(0) { $0 + Int($1) })
    }

    static func int(_ device: IOHIDDevice, _ key: String) -> Int? {
        IOHIDDeviceGetProperty(device, key as CFString) as? Int
    }

    static func note(_ s: String) { trace?.append(s) }
}

final class Model: ObservableObject {
    @Published var devices: [Device] = []
    private let queue = DispatchQueue(label: "baterias.leitura", qos: .utility)
    private var busy = false

    func refresh() { // sempre chamado na thread principal
        if busy { return }
        busy = true
        queue.async {
            let list = Reader.devices()
            DispatchQueue.main.async {
                self.busy = false
                if self.devices != list { self.devices = list }
            }
        }
    }
}

// MARK: - Barra de menus

enum StatusImage {
    // Uma imagem "template" so: o macOS cuida da cor em barra clara, escura ou selecionada.
    static func make(_ devices: [Device]) -> NSImage {
        let height: CGFloat = 18, gap: CGFloat = 4, between: CGFloat = 10
        let font = NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .medium)
        // Aparelho dormindo fica apagado; o modo template respeita a transparencia.
        var parts: [(NSImage, NSAttributedString, CGFloat)] = devices.map {
            let alpha: CGFloat = $0.stale ? 0.4 : 1
            let attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: NSColor.black.withAlphaComponent(alpha)]
            return (symbol($0.kind.symbol), NSAttributedString(string: "\($0.percent)%", attributes: attributes), alpha)
        }
        if parts.isEmpty { parts = [(symbol("battery.100"), NSAttributedString(), 1)] }

        var width = between * CGFloat(parts.count - 1)
        for (icon, text, _) in parts { width += icon.size.width + (text.length > 0 ? gap + ceil(text.size().width) : 0) }

        let image = NSImage(size: NSSize(width: ceil(width), height: height), flipped: false) { _ in
            var x: CGFloat = 0
            for (icon, text, alpha) in parts {
                icon.draw(in: NSRect(x: x, y: (height - icon.size.height) / 2, width: icon.size.width, height: icon.size.height),
                          from: .zero, operation: .sourceOver, fraction: alpha)
                x += icon.size.width
                if text.length > 0 {
                    let size = text.size()
                    text.draw(at: NSPoint(x: x + gap, y: (height - size.height) / 2))
                    x += gap + ceil(size.width)
                }
                x += between
            }
            return true
        }
        image.isTemplate = true
        return image
    }

    private static func symbol(_ name: String) -> NSImage {
        let config = NSImage.SymbolConfiguration(pointSize: 13, weight: .regular)
        let image = NSImage(systemSymbolName: name, accessibilityDescription: nil)
            ?? NSImage(systemSymbolName: "battery.100", accessibilityDescription: nil)
        return image?.withSymbolConfiguration(config) ?? NSImage()
    }
}

// MARK: - Painel, no estilo do widget Baterias

struct Ring: View {
    let device: Device

    var body: some View {
        ZStack {
            Circle().stroke(Color.primary.opacity(0.12), lineWidth: 4)
            Circle()
                .trim(from: 0, to: CGFloat(device.percent) / 100)
                .stroke(device.stale ? Color.secondary : device.percent <= 20 ? Color.red : Color.green,
                        style: StrokeStyle(lineWidth: 4, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Image(systemName: device.kind.symbol).font(.system(size: 15))
                .foregroundColor(device.stale ? .secondary : .primary)
            if device.charging {
                Image(systemName: "bolt.fill")
                    .font(.system(size: 9, weight: .bold))
                    .foregroundColor(.green)
                    .offset(x: 14, y: -14)
            }
        }
        .frame(width: 40, height: 40)
        .animation(.easeOut(duration: 0.4), value: device.percent)
    }
}

struct Panel: View {
    @ObservedObject var model: Model
    @State private var atLogin = SMAppService.mainApp.status == .enabled

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Battery Control").font(.headline)
            if model.devices.isEmpty {
                Text("Nenhum aparelho informando a bateria.")
                    .font(.callout)
                    .foregroundColor(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            ForEach(model.devices) { device in
                HStack(spacing: 12) {
                    Ring(device: device)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(device.name).lineLimit(1).truncationMode(.tail)
                        if !device.detail.isEmpty {
                            Text(device.detail).font(.caption).foregroundColor(.secondary)
                        }
                    }
                    Spacer(minLength: 8)
                    Text("\(device.percent)%").font(.title3.weight(.semibold)).monospacedDigit()
                        .foregroundColor(device.stale ? .secondary : .primary)
                }
                .accessibilityElement(children: .combine)
            }
            Divider()
            HStack {
                Toggle("Abrir ao iniciar sessão", isOn: Binding(get: { atLogin }, set: setLogin))
                    .toggleStyle(.checkbox)
                Spacer()
                Button("Sair") { NSApplication.shared.terminate(nil) }
            }
            .font(.callout)
        }
        .padding(16)
        .frame(width: 300)
    }

    private func setLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch { NSSound.beep() }
        atLogin = SMAppService.mainApp.status == .enabled
    }
}

// MARK: - App

final class AppDelegate: NSObject, NSApplicationDelegate {
    private let model = Model()
    private let popover = NSPopover()
    private var item: NSStatusItem?
    private var timer: Timer?
    private var watch: AnyCancellable?

    func applicationDidFinishLaunching(_ notification: Notification) {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.target = self
        item.button?.action = #selector(toggle)
        self.item = item

        let host = NSHostingController(rootView: Panel(model: model))
        host.sizingOptions = .preferredContentSize
        popover.contentViewController = host
        popover.behavior = .transient

        watch = model.$devices.sink { [weak self] devices in
            guard let button = self?.item?.button else { return }
            button.image = StatusImage.make(devices)
            let text = devices.map { "\($0.name): \($0.percent)%" }.joined(separator: "\n")
            button.toolTip = text.isEmpty ? "Nenhuma bateria encontrada" : text
            button.setAccessibilityLabel(text.isEmpty ? "Battery Control" : text)
        }

        let timer = Timer(timeInterval: 10, target: self, selector: #selector(refresh), userInfo: nil, repeats: true)
        timer.tolerance = 2
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(refresh), name: NSWorkspace.didWakeNotification, object: nil)
        refresh()
    }

    @objc private func refresh() { model.refresh() }

    @objc private func toggle() {
        guard let button = item?.button else { return }
        if popover.isShown { popover.performClose(nil); return }
        refresh()
        popover.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
        NSApp.activate(ignoringOtherApps: true)
        popover.contentViewController?.view.window?.makeKey()
    }
}

if CommandLine.arguments.contains("--diag") {
    Reader.diagnose()
} else {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    app.setActivationPolicy(.accessory)
    withExtendedLifetime(delegate) { app.run() }
}
