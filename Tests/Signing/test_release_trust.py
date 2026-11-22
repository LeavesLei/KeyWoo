"""Public-release checks must reject preview signatures and recheck real artifacts."""
import copy
import importlib.util
from pathlib import Path
import sys
import unittest
from unittest import mock


SCRIPTS = Path(__file__).resolve().parents[2] / "scripts"
spec = importlib.util.spec_from_file_location("keywoo_release_trust_tests", SCRIPTS / "verify-release.py")
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)
with mock.patch.object(sys, "path", [str(SCRIPTS)] + sys.path):
    import macos_distribution


class PublicReleaseTrustTests(unittest.TestCase):
    def setUp(self):
        ticket = {"submissionID": "755c62c1-4a73-4af5-8eb2-37da05073b18", "status": "Accepted",
                  "ticketStapled": True, "ticketValidated": True, "gatekeeperAccepted": True}
        self.manifest = {"signing": "developer-id", "developerIDSigned": True,
                         "secureTimestamp": True, "hardenedRuntime": True, "notarized": True,
                         "certificateSHA1": "A" * 40, "teamID": "ABCDE12345",
                         "notarization": {"application": ticket, "diskImage": copy.deepcopy(ticket)}}

    def verify(self):
        release.verify_macos_notarization(Path("/release"), "KeyWoo-1.0.5", self.manifest)

    def test_local_or_partly_notarized_packages_are_rejected_before_native_tools(self):
        valid = copy.deepcopy(self.manifest)
        for key, bad in (("signing", "fixed-local-identity"), ("developerIDSigned", False),
                         ("notarized", False), ("secureTimestamp", False), ("hardenedRuntime", False)):
            self.manifest = {**valid, key: bad}
            with self.subTest(field=key), mock.patch.object(macos_distribution, "run") as native:
                with self.assertRaises(ValueError):
                    self.verify()
                native.assert_not_called()

    def test_both_containers_need_accepted_submissions_and_stapled_tickets(self):
        valid = copy.deepcopy(self.manifest)
        for container in ("application", "diskImage"):
            for key, bad in (("status", "Invalid"), ("ticketValidated", False), ("submissionID", "")):
                self.manifest = copy.deepcopy(valid)
                self.manifest["notarization"][container][key] = bad
                with self.subTest(container=container, field=key), self.assertRaises(ValueError):
                    self.verify()

    def test_manifest_claims_require_native_signatures_tickets_and_gatekeeper_checks(self):
        with mock.patch.object(macos_distribution, "Identity") as identity, \
                mock.patch.object(macos_distribution, "run") as native, \
                mock.patch.object(release.subprocess, "run") as extract:
            self.verify()
        self.assertEqual(identity.return_value.verify.call_count, 2)
        self.assertEqual(identity.return_value.verify.call_args_list[0].kwargs, {"application": False})
        commands = [call.args[0] for call in native.call_args_list]
        self.assertEqual(sum(command[:3] == ["xcrun", "stapler", "validate"] for command in commands), 2)
        self.assertEqual(sum(command[0] == "/usr/sbin/spctl" for command in commands), 2)
        self.assertIn("/usr/bin/ditto", extract.call_args.args[0])

    def test_native_rejection_aborts_even_when_manifest_claims_success(self):
        with mock.patch.object(macos_distribution, "Identity"), \
                mock.patch.object(macos_distribution, "run", side_effect=RuntimeError("Gatekeeper rejected")):
            with self.assertRaisesRegex(RuntimeError, "Gatekeeper rejected"):
                self.verify()


if __name__ == "__main__":
    unittest.main()
