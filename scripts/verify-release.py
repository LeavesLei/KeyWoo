#!/usr/bin/env python3
"""Verify the four release artifacts and write download checksums.

Requires macOS package read-back checks and Windows installation/upgrade/uninstall
checks. These are build gates, not a claim of physical Windows audio/keyboard QA.
"""
import argparse
import gzip
import hashlib
import io
import json
from pathlib import Path
import re
import subprocess
import tempfile
import uuid
import zipfile


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            result.update(chunk)
    return result.hexdigest()


def sound_catalogue(archive, files, prefix, archive_prefix=""):
    catalogues = {"manifest.json", "synthetic-manifest.json", "hifi-manifest.json", "street-beat-manifest.json"}
    hashes = {}
    expected = {}
    preset_count = hi_fi_count = 0
    with zipfile.ZipFile(archive) as bundle:
        for item in files:
            if not item["path"].startswith(prefix):
                continue
            relative = item["path"][len(prefix):]
            if relative not in catalogues and not relative.endswith((".wav", ".wav.gz")):
                continue
            data = bundle.read(archive_prefix + item["path"])
            if hashlib.sha256(data).hexdigest() != item["sha256"]:
                raise ValueError("Packaged sound asset differs from manifest: " + relative)
            if relative in catalogues:
                packs = json.loads(data)["packs"]
                for pack in packs.values():
                    if pack["file"] in expected:
                        raise ValueError("Duplicate sound catalogue entry: " + pack["file"])
                    expected[pack["file"]] = pack["sha256"]
                if relative == "hifi-manifest.json":
                    hi_fi_count = len(packs)
                else:
                    preset_count += len(packs)
            if relative.endswith(".wav.gz"):
                relative = relative.removesuffix(".gz")
                with gzip.GzipFile(fileobj=io.BytesIO(data)) as compressed:
                    data = compressed.read(25_000_000)
                if len(data) == 25_000_000:
                    raise ValueError("Packaged recording is too large: " + relative)
            if relative in hashes:
                raise ValueError("Duplicate packaged sound asset: " + relative)
            hashes[relative] = hashlib.sha256(data).hexdigest()
    if not {"manifest.json", "synthetic-manifest.json"} <= hashes.keys() or expected != {
            path: value for path, value in hashes.items() if path.endswith(".wav")
    }:
        raise ValueError("Packaged sounds do not match their catalogues")
    return hashes, preset_count, hi_fi_count


def verify_macos_notarization(folder, prefix, manifest):
    required = ("developerIDSigned", "secureTimestamp", "hardenedRuntime", "notarized")
    if manifest.get("signing") != "developer-id" or any(manifest.get(key) is not True for key in required):
        raise ValueError("Mac public distribution requires Developer ID, Hardened Runtime, a secure timestamp and notarization")
    fingerprint = manifest.get("certificateSHA1", "")
    team = manifest.get("teamID", "")
    if not re.fullmatch(r"[A-Fa-f0-9]{40}", fingerprint) or not re.fullmatch(r"[A-Z0-9]{10}", team):
        raise ValueError("Mac distribution manifest must identify the certificate and Apple team")
    evidence = manifest.get("notarization", {})
    for name in ("application", "diskImage"):
        report = evidence.get(name, {})
        if report.get("status") != "Accepted" or any(report.get(key) is not True for key in (
                "ticketStapled", "ticketValidated", "gatekeeperAccepted")):
            raise ValueError("Missing accepted notarization and validated ticket for Mac " + name)
        try:
            uuid.UUID(report["submissionID"])
        except (KeyError, TypeError, ValueError) as error:
            raise ValueError("Missing Apple notarization submission ID for Mac " + name) from error

    # Re-evaluate the downloaded artifacts on macOS using only their public
    # signatures and tickets. No signing identity or private key is required.
    from macos_distribution import Identity, run
    identity = Identity(fingerprint.upper(), team)
    image = folder / (prefix + "-mac-arm64.dmg")
    identity.verify(image, application=False)
    run(["xcrun", "stapler", "validate", image])
    run(["/usr/sbin/spctl", "--assess", "--verbose=4", "--type", "open", "--context", "context:primary-signature", image])
    with tempfile.TemporaryDirectory(prefix="keywoo-trusted-release-") as temporary:
        extracted = Path(temporary)
        subprocess.run(["/usr/bin/ditto", "-x", "-k", str(folder / (prefix + "-mac-arm64.zip")), str(extracted)], check=True)
        app = extracted / "KeyWoo.app"
        identity.verify(app)
        run(["xcrun", "stapler", "validate", app])
        run(["/usr/sbin/spctl", "--assess", "--verbose=4", "--type", "execute", app])


def verify(folder, version, require_macos_notarization=False):
    prefix = "KeyWoo-" + version
    mac = json.loads((folder / (prefix + "-mac-arm64-manifest.json")).read_text())
    win = json.loads((folder / (prefix + "-win-x64-manifest.json")).read_text(encoding="utf-8-sig"))
    if mac["version"] != version or win["version"] != version or mac["build"] != win["build"]:
        raise ValueError("Platform version/build mismatch")
    if not mac.get("sourceCommit") or mac["sourceCommit"] != win.get("sourceCommit") or mac.get("sourceDirty") is not False:
        raise ValueError("Both platform packages must come from the same clean committed source")
    if tuple(map(int, version.split("."))) >= (1, 0, 7):
        effects = ("edgeGlowVerified", "energyVerified", "pulseVerified", "keyBurstVerified", "interfaceVerified")
        if any(win.get(check) is not True for check in effects):
            raise ValueError("Windows release requires native verification of all four desktop effects and their interface")
    mac_sounds, preset_count, hi_fi_count = sound_catalogue(
        folder / (prefix + "-mac-arm64.zip"), mac["appFiles"], "Contents/Resources/KeyboardSounds/", "KeyWoo.app/")
    win_sounds, win_count, win_hi_fi_count = sound_catalogue(
        folder / win["archive"], win["files"], "Assets/KeyboardSounds/")
    if mac_sounds != win_sounds:
        differing = sorted(path for path in mac_sounds.keys() | win_sounds.keys()
                           if mac_sounds.get(path) != win_sounds.get(path))
        raise ValueError("Platform audio assets differ: " + ", ".join(differing))
    if hi_fi_count != win_hi_fi_count or win.get("packagedHiFiPresetCount", 0) != hi_fi_count:
        raise ValueError("Platform Hi-Fi sound catalogues are incomplete or differ")
    if not (mac["archiveContentsVerified"] and mac["diskImageContentsVerified"] and
            win["archiveContentsVerified"] and win["installerTested"] and
            win["packagedPresetCount"] == win_count == preset_count):
        raise ValueError("Package verification gates have not passed")
    expected = {item["file"]: item["sha256"] for item in mac["artifacts"]}
    expected.update({win["archive"]: win["sha256"], win["installer"]: win["installerSha256"]})
    required = {prefix + suffix for suffix in ("-mac-arm64.dmg", "-mac-arm64.zip", "-win-x64.zip", "-win-x64-setup.exe")}
    if set(expected) != required:
        raise ValueError("Release must contain exactly the expected four platform packages")
    for name, sha in expected.items():
        if digest(folder / name) != sha:
            raise ValueError("Release artifact checksum mismatch: " + name)
    if require_macos_notarization:
        verify_macos_notarization(folder, prefix, mac)
    for suffix in ("-mac-arm64-manifest.json", "-win-x64-manifest.json"):
        name = prefix + suffix
        expected[name] = digest(folder / name)
    (folder / "SHA256SUMS.txt").write_text("".join(sha + "  " + name + "\n" for name, sha in sorted(expected.items())))
    print(json.dumps({"version": version, "build": mac["build"], "verifiedArtifacts": 4,
                      "verifiedSharedAudioFiles": len(mac_sounds), "hiFiRecordings": hi_fi_count,
                      "macosTrustedDistributionVerified": require_macos_notarization,
                      "windowsHardwareKeyboardTested": win["hardwareKeyboardTested"],
                      "windowsDevicePlaybackTested": win["devicePlaybackTested"]}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--version", default="1.0.0")
    parser.add_argument("--require-macos-notarization", action="store_true",
                        help="Recheck Developer ID signatures, notarization tickets and Gatekeeper on macOS.")
    args = parser.parse_args()
    verify(args.directory, args.version, args.require_macos_notarization)
