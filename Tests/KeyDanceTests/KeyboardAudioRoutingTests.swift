import CoreAudio
import Foundation
import Testing
@testable import KeyDance

struct KeyboardAudioRoutingTests {
    private let speakers = KeyboardOutputDevice(id: "fixture.speakers", name: "Speakers", deviceID: 21)
    private let headset = KeyboardOutputDevice(id: "fixture.usb", name: "USB", deviceID: 31)
    private enum DeviceError: Error { case cannotStart }

    @Test @MainActor func preferencesSurviveDisconnectionAndHardwareIDsCanChange() throws {
        let state = KeyboardAudioRouting(observeHardware: false)
        state.replaceDevices([speakers, headset], defaultID: speakers.deviceID)
        state.select(uid: headset.id)
        try state.activate { id in
            #expect(id == headset.deviceID)
            return headset.deviceID
        }
        #expect(state.activeDeviceUID == headset.id && !state.usingFallback)

        state.replaceDevices([speakers], defaultID: speakers.deviceID)
        try state.activate { id in
            #expect(id == nil)
            return speakers.deviceID
        }
        #expect(state.preferredUID == headset.id)
        #expect(state.activeDeviceUID == speakers.id && state.usingFallback)

        let returned = KeyboardOutputDevice(id: headset.id, name: headset.name, deviceID: 137)
        state.replaceDevices([speakers, returned], defaultID: speakers.deviceID)
        try state.activate { id in
            #expect(id == returned.deviceID)
            return returned.deviceID
        }
        #expect(state.activeDeviceUID == headset.id && !state.usingFallback)
        #expect(state.defaultDeviceName == speakers.name)
    }

    @Test @MainActor func deniedOrIgnoredBindingFallsBackToVerifiedActualDevice() throws {
        let state = KeyboardAudioRouting(observeHardware: false)
        state.replaceDevices([speakers, headset], defaultID: speakers.deviceID)
        state.select(uid: headset.id)
        for rejectsBinding in [true, false] {
            var attempts: [AudioDeviceID?] = []
            try state.activate { requested in
                attempts.append(requested)
                if rejectsBinding && requested != nil { throw DeviceError.cannotStart }
                return speakers.deviceID
            }
            #expect(attempts == [headset.deviceID, nil])
            #expect(state.usingFallback && state.activeDeviceUID == speakers.id)
            #expect(state.preferredUID == headset.id)
        }
    }

    @Test @MainActor func systemModeUsesNativeDefaultAndNeverPinsIt() throws {
        let state = KeyboardAudioRouting(observeHardware: false)
        var changes = 0
        state.onRouteChange = { changes += 1 }
        state.replaceDevices([speakers, headset], defaultID: speakers.deviceID)
        state.replaceDevices([speakers, headset], defaultID: speakers.deviceID)
        state.select(uid: nil)
        #expect(changes == 1)
        for device in [speakers, headset] {
            state.replaceDevices([speakers, headset], defaultID: device.deviceID)
            try state.activate { requested in
                #expect(requested == nil)
                return device.deviceID
            }
            #expect(state.activeDeviceUID == device.id && !state.usingFallback)
        }
        #expect(changes == 2)
        state.clearActive()
        #expect(state.activeDeviceUID == nil && state.preferredUID == nil)
    }
}
