import AudioToolbox
import Combine
import CoreAudio
import Foundation

struct KeyboardOutputDevice: Identifiable, Equatable {
    let id: String       // Persistent HAL device UID, unlike the transient AudioDeviceID.
    let name: String
    let deviceID: AudioDeviceID
}

/// Tracks output inventory separately from the render callback. All HAL notifications
/// and changes to the AVAudioEngine graph are serialized on the main actor.
@MainActor
final class KeyboardAudioRouting: ObservableObject {
    @Published private(set) var devices: [KeyboardOutputDevice] = []
    @Published private(set) var defaultDeviceID: AudioDeviceID?
    @Published private(set) var activeDeviceUID: String?
    @Published private(set) var usingFallback = false
    private(set) var preferredUID: String?
    var onRouteChange: (() -> Void)?
    var defaultDeviceName: String? { devices.first { $0.deviceID == defaultDeviceID }?.name }
    var preferredDevice: KeyboardOutputDevice? { devices.first { $0.id == preferredUID } }
    private var listeners: [(AudioObjectPropertyAddress, AudioObjectPropertyListenerBlock)] = []
    private static let system = AudioObjectID(kAudioObjectSystemObject)

    init(observeHardware: Bool) {
        guard observeHardware else { return }
        for selector in [kAudioHardwarePropertyDevices, kAudioHardwarePropertyDefaultOutputDevice] {
            var address = Self.address(selector)
            let listener: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
                Task { @MainActor [weak self] in self?.refresh() }
            }
            if AudioObjectAddPropertyListenerBlock(Self.system, &address, .main, listener) == noErr {
                listeners.append((address, listener))
            }
        }
        refresh()
    }

    deinit {
        for (var address, listener) in listeners {
            AudioObjectRemovePropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, .main, listener)
        }
    }

    func select(uid: String?) {
        guard preferredUID != uid else { return }
        preferredUID = uid
        onRouteChange?()
    }

    func refresh() {
        replaceDevices(Self.outputDevices(), defaultID: Self.systemDefaultOutputID())
    }

    func replaceDevices(_ outputs: [KeyboardOutputDevice], defaultID: AudioDeviceID?) {
        guard outputs != devices || defaultID != defaultDeviceID else { return }
        if outputs != devices { devices = outputs }
        if defaultDeviceID != defaultID { defaultDeviceID = defaultID }
        onRouteChange?()
    }

    /// Each attempt constructs and starts a fresh graph; its result is the actual
    /// output unit device read back *after* start. nil requests the native default.
    func activate(_ startGraph: (AudioDeviceID?) throws -> AudioDeviceID) throws {
        if let device = preferredDevice, let actual = try? startGraph(device.deviceID),
           actual == device.deviceID {
            updateActive(device.id, fallback: false)
            return
        }
        let actual = try startGraph(nil)
        confirmActive(deviceID: actual)
    }

    func confirmActive(deviceID: AudioDeviceID) {
        let uid = devices.first { $0.deviceID == deviceID }?.id
        updateActive(uid, fallback: preferredUID != nil && uid != preferredUID)
    }

    func clearActive() { updateActive(nil, fallback: false) }

    private func updateActive(_ uid: String?, fallback: Bool) {
        if uid != activeDeviceUID { activeDeviceUID = uid }
        if fallback != usingFallback { usingFallback = fallback }
    }

    static func systemDefaultOutputID() -> AudioDeviceID? {
        var id = AudioDeviceID(kAudioObjectUnknown)
        var size = UInt32(MemoryLayout.size(ofValue: id))
        var property = address(kAudioHardwarePropertyDefaultOutputDevice)
        guard AudioObjectGetPropertyData(system, &property, 0, nil, &size, &id) == noErr,
              id != kAudioObjectUnknown else { return nil }
        return id
    }

    private static func outputDevices() -> [KeyboardOutputDevice] {
        var property = address(kAudioHardwarePropertyDevices)
        var bytes: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(system, &property, 0, nil, &bytes) == noErr, bytes > 0 else { return [] }
        var ids = [AudioDeviceID](repeating: 0, count: Int(bytes) / MemoryLayout<AudioDeviceID>.stride)
        let status = ids.withUnsafeMutableBytes { buffer in
            AudioObjectGetPropertyData(system, &property, 0, nil, &bytes, buffer.baseAddress!)
        }
        guard status == noErr else { return [] }
        return ids.prefix(Int(bytes) / MemoryLayout<AudioDeviceID>.stride).compactMap { id in
            var outputs = address(kAudioDevicePropertyStreams, scope: kAudioDevicePropertyScopeOutput)
            var streamBytes: UInt32 = 0
            guard AudioObjectGetPropertyDataSize(id, &outputs, 0, nil, &streamBytes) == noErr, streamBytes > 0,
                  let uid = stringProperty(id, selector: kAudioDevicePropertyDeviceUID),
                  let name = stringProperty(id, selector: kAudioObjectPropertyName) else { return nil }
            return KeyboardOutputDevice(id: uid, name: name, deviceID: id)
        }.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    private static func stringProperty(_ device: AudioDeviceID, selector: AudioObjectPropertySelector) -> String? {
        var property = address(selector)
        var value: Unmanaged<CFString>?
        var bytes = UInt32(MemoryLayout.size(ofValue: value))
        guard AudioObjectGetPropertyData(device, &property, 0, nil, &bytes, &value) == noErr else { return nil }
        return value?.takeRetainedValue() as String?
    }

    private static func address(_ selector: AudioObjectPropertySelector,
                                scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
    }
}
