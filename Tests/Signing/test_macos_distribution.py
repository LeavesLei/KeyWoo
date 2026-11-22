"""Regression checks for the trusted distribution boundary; no Apple credentials."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import plistlib
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

SCRIPTS = Path(__file__).resolve().parents[2] / "scripts"
with mock.patch.object(sys, "path", [str(SCRIPTS)] + sys.path):
    import macos_distribution as distribution


class DeveloperIDVerificationTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix="keywoo-distribution-tests-")
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.app = self.root / "KeyWoo.app"
        (self.app / "Contents/MacOS").mkdir(parents=True)
        (self.app / "Contents/MacOS/KeyDance").write_bytes(b"fixture")
        (self.app / "Contents/Info.plist").write_bytes(plistlib.dumps({
            "CFBundleIdentifier": "app.keydance.mac", "CFBundleExecutable": "KeyDance"}))
        self.certificate = b"public certificate fixture"
        self.fingerprint = hashlib.sha1(self.certificate).hexdigest().upper()
        self.team = "A1B2C3D4E5"
        self.identity = distribution.Identity(self.fingerprint, self.team)
        self.display = (f"Identifier=app.keydance.mac\nTeamIdentifier={self.team}\n"
                        "CodeDirectory v=20500 flags=0x10000(runtime) hashes=5+7\n"
                        "Timestamp=Nov 22, 2026 at 12:00:00\n")
        self.commands = []

    def runner(self, arguments, **kwargs):
        command = list(map(str, arguments))
        self.commands.append(command)
        if "--extract-certificates=" in " ".join(command):
            prefix = next(argument.split("=", 1)[1] for argument in command if argument.startswith("--extract-certificates="))
            Path(prefix + "0").write_bytes(self.certificate)
        if "-archs" in command:
            return "arm64 x86_64"
        if "--display" in command:
            return self.display
        return ""

    def test_environment_rejects_missing_or_inexact_identity_before_tools(self):
        with mock.patch.dict(os.environ, {}, clear=True), self.assertRaisesRegex(RuntimeError, "SHA-1"):
            distribution.Identity.from_environment()
        with mock.patch.dict(os.environ, {"KEYWOO_DEVELOPER_ID_SHA1": self.fingerprint,
                                          "KEYWOO_APPLE_TEAM_ID": "WRONG"}, clear=True), self.assertRaisesRegex(RuntimeError, "team ID"):
            distribution.Identity.from_environment()

    def test_apple_anchor_certificate_type_team_and_exact_leaf_are_required(self):
        with mock.patch.object(distribution, "run", side_effect=self.runner):
            result = self.identity.verify(self.app)
        self.assertTrue(result["developerIDSigned"])
        requirement = next(command[command.index("-R") + 1] for command in self.commands if "-R" in command)
        self.assertIn("anchor apple generic", requirement)
        self.assertIn(distribution.DEVELOPER_ID_OID, requirement)
        self.assertIn(self.team, requirement)
        self.assertIn('identifier "app.keydance.mac"', requirement)
        displayed_arches = [command[command.index("--architecture")+1] for command in self.commands if "--architecture" in command]
        self.assertEqual(displayed_arches, ["arm64", "x86_64"])

    def test_wrong_team_missing_timestamp_or_runtime_is_a_hard_failure(self):
        for invalid in (self.display.replace(self.team, "F1E2D3C4B5"),
                        self.display.replace("Timestamp=", "Signed Time="),
                        self.display.replace("0x10000(runtime)", "0x0(none)")):
            with self.subTest(display=invalid), mock.patch.object(distribution, "run", side_effect=self.runner):
                previous, self.display = self.display, invalid
                try:
                    with self.assertRaises(RuntimeError):
                        self.identity.verify(self.app)
                finally:
                    self.display = previous

    def test_embedded_leaf_mismatch_cannot_pass_based_on_displayed_name(self):
        identity = distribution.Identity("F" * 40, self.team)
        with mock.patch.object(distribution, "run", side_effect=self.runner), self.assertRaisesRegex(RuntimeError, "pinned"):
            identity.verify(self.app)

    def test_unavailable_identity_never_reaches_codesign(self):
        with mock.patch.object(distribution, "run", side_effect=self.runner), self.assertRaisesRegex(RuntimeError, "unavailable"):
            self.identity.sign(self.app)
        self.assertFalse(any(command[0].endswith("codesign") for command in self.commands))

    def test_signed_app_enables_runtime_and_timestamp_without_debug_entitlements(self):
        with mock.patch.object(distribution.Identity, "check", return_value={}), \
             mock.patch.object(distribution.Identity, "verify", return_value={}), \
             mock.patch.object(distribution, "run", side_effect=self.runner):
            self.identity.sign(self.app)
        command = self.commands[0]
        self.assertIn("--timestamp", command)
        self.assertEqual(command[command.index("--options") + 1], "runtime")
        self.assertNotIn("--timestamp=none", command)
        self.assertNotIn("--entitlements", command)

    def test_stapling_and_gatekeeper_must_both_succeed(self):
        with mock.patch.object(distribution, "run", side_effect=self.runner):
            result = distribution.staple_and_verify(self.app)
        self.assertTrue(result["gatekeeperAccepted"])
        self.assertEqual([command[:3] for command in self.commands[:2]], [["xcrun", "stapler", "staple"], ["xcrun", "stapler", "validate"]])
        self.assertIn("--assess", self.commands[-1])
        with mock.patch.object(distribution, "run", side_effect=RuntimeError("invalid ticket")), self.assertRaisesRegex(RuntimeError, "invalid ticket"):
            distribution.staple_and_verify(self.app)

    def test_invalid_notarization_is_recorded_and_never_reported_as_accepted(self):
        report = self.root / "notary.json"
        process = subprocess.CompletedProcess([], 1, json.dumps({"status": "Invalid", "id": "submission-fixture"}), "")
        with mock.patch.object(distribution, "notarization_authentication", return_value=["--keychain-profile", "fixture"]), \
             mock.patch.object(distribution.subprocess, "run", return_value=process), \
             mock.patch.object(distribution, "run", return_value=""), \
             self.assertRaisesRegex(RuntimeError, "not accepted"):
            distribution.notarize(self.root / "KeyWoo.zip", report)
        self.assertEqual(json.loads(report.read_text())["status"], "Invalid")

    def test_notary_api_key_is_an_owner_only_file_and_credentials_never_use_password_argv(self):
        key = self.root / "key.p8"
        key.write_bytes(b"private key fixture")
        environment = {"KEYWOO_NOTARY_KEY_PATH": str(key), "KEYWOO_NOTARY_KEY_ID": "A1B2C3D4E5",
                       "KEYWOO_NOTARY_ISSUER_ID": "12345678-1234-1234-1234-123456789012"}
        key.chmod(0o644)
        with mock.patch.dict(os.environ, environment, clear=True), self.assertRaisesRegex(RuntimeError, "owner-only"):
            distribution.notarization_authentication()
        key.chmod(0o600)
        with mock.patch.dict(os.environ, environment, clear=True):
            arguments = distribution.notarization_authentication()
        self.assertNotIn("--password", arguments)
        self.assertEqual(arguments[arguments.index("--key")+1], str(key.resolve()))


class EphemeralKeychainCleanupTests(unittest.TestCase):
    def test_keychain_tool_failure_still_removes_private_files(self):
        spec = importlib.util.spec_from_file_location("prepare_signing_fixture", SCRIPTS / "prepare-macos-signing.py")
        prepare = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(prepare)
        with tempfile.TemporaryDirectory(prefix="keywoo-cleanup-test-") as parent:
            directory = Path(parent) / "private"
            directory.mkdir()
            (directory / "keywoo-release.keychain-db").write_bytes(b"fixture")
            (directory / "notary-key.p8").write_bytes(b"fixture")
            with mock.patch.object(prepare, "tool", side_effect=RuntimeError("keychain unavailable")), self.assertRaises(RuntimeError):
                prepare.cleanup(directory)
            self.assertFalse(directory.exists())


if __name__ == "__main__":
    unittest.main()
