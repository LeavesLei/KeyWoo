"""Developer ID signing and notarization for KeyWoo's public Mac packages.

Local identities stay in signing_support. This module accepts only an exact
Developer ID Application identity chained to Apple and the expected team.
References: https://developer.apple.com/developer-id/
https://developer.apple.com/documentation/security/customizing-the-notarization-workflow
"""
from __future__ import annotations

from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import ssl
import subprocess
import tempfile
import uuid

IDENTIFIER = "app.keydance.mac"
DEVELOPER_ID_OID = "1.2.840.113635.100.6.1.13"


def run(arguments, *, timeout=90):
    result = subprocess.run([str(value) for value in arguments], capture_output=True, text=True,
                            timeout=timeout, env=dict(os.environ, LC_ALL="C", LANG="C"))
    if result.returncode:
        # Tool output may contain an account name, but credentials are only
        # provided through files or a Keychain profile, never printed here.
        raise RuntimeError(f"{Path(str(arguments[0])).name} failed ({result.returncode}). "
                           "See the signing or notarization report for details.")
    return result.stdout + "\n" + result.stderr


@dataclass(frozen=True)
class Identity:
    fingerprint: str
    team: str
    keychain: Path | None = None

    @classmethod
    def from_environment(cls):
        fingerprint = os.environ.get("KEYWOO_DEVELOPER_ID_SHA1", "").upper()
        team = os.environ.get("KEYWOO_APPLE_TEAM_ID", "")
        if not re.fullmatch(r"[A-F0-9]{40}", fingerprint):
            raise RuntimeError("Set KEYWOO_DEVELOPER_ID_SHA1 to the full Developer ID certificate SHA-1.")
        if not re.fullmatch(r"[A-Z0-9]{10}", team):
            raise RuntimeError("Set KEYWOO_APPLE_TEAM_ID to the 10-character Apple Developer team ID.")
        location = os.environ.get("KEYWOO_DEVELOPER_ID_KEYCHAIN")
        keychain = Path(location).resolve(strict=True) if location else None
        return cls(fingerprint, team, keychain)

    @property
    def requirement(self):
        # The Apple anchor and Developer ID Application OID distinguish this
        # from self-signed certificates and Mac App Store signing identities.
        return (f'anchor apple generic and certificate leaf[field.{DEVELOPER_ID_OID}] exists '
                f'and certificate leaf[subject.OU] = "{self.team}"')

    @property
    def application_requirement(self):
        return f'identifier "{IDENTIFIER}" and {self.requirement}'

    @property
    def keychain_arguments(self):
        return ["--keychain", str(self.keychain)] if self.keychain else []

    def check(self):
        keychains = [self.keychain] if self.keychain else []
        identities = run(["/usr/bin/security", "find-identity", "-v", "-p", "codesigning", *keychains])
        if not re.search(r"\b" + self.fingerprint + r"\b", identities, re.IGNORECASE):
            raise RuntimeError("The pinned Developer ID private-key identity is unavailable or untrusted.")
        certificates = run(["/usr/bin/security", "find-certificate", "-a", "-p", *keychains])
        for pem in re.findall(r"-----BEGIN CERTIFICATE-----.*?-----END CERTIFICATE-----", certificates, re.DOTALL):
            der = ssl.PEM_cert_to_DER_cert(pem)
            if hashlib.sha1(der).hexdigest().upper() != self.fingerprint:
                continue
            with tempfile.TemporaryDirectory(prefix="keywoo-public-certificate-") as directory:
                path = Path(directory) / "developer-id.cer"
                path.write_bytes(der)
                # Validate the public certificate chain and intended usage,
                # then require Apple's Developer ID Application extension.
                run(["/usr/bin/security", "verify-cert", "-c", path, "-p", "codeSign",
                     *(["-k", self.keychain] if self.keychain else [])])
                details = run(["/usr/bin/openssl", "x509", "-inform", "DER", "-in", path,
                               "-noout", "-text", "-subject", "-nameopt", "RFC2253"])
            if DEVELOPER_ID_OID not in details or not re.search(r"(?:^|[, ])OU\s*=\s*" + self.team + r"(?:[,\s]|$)", details):
                raise RuntimeError("The pinned certificate is not a Developer ID Application certificate for the expected team.")
            return {"developerIDReady": True, "certificateSHA1": self.fingerprint, "teamID": self.team}
        raise RuntimeError("The pinned Developer ID public certificate was not found.")

    def verify(self, path: Path, *, application=True):
        requirement = self.application_requirement if application else self.requirement
        run(["/usr/bin/codesign", "--verify", "--strict", "--all-architectures", "-R", "=" + requirement,
             *(["--deep"] if application else []), path])
        details = run(["/usr/bin/codesign", "--display", "--verbose=4", path])
        if not re.search(r"^TeamIdentifier=" + self.team + r"$", details, re.MULTILINE):
            raise RuntimeError("The signed artifact has an unexpected Apple team ID.")
        if not re.search(r"^Timestamp=.+$", details, re.MULTILINE):
            raise RuntimeError("The Developer ID signature has no secure timestamp.")
        if application and not re.search(r"^CodeDirectory .*flags=.*\bruntime\b", details, re.MULTILINE):
            raise RuntimeError("The application signature must enable Hardened Runtime.")
        if application:
            # Validate every executable slice, including an eventual universal
            # build, rather than trusting the host architecture's display.
            info = plistlib.loads((path / "Contents/Info.plist").read_bytes())
            if info.get("CFBundleIdentifier") != IDENTIFIER:
                raise RuntimeError("Unexpected KeyWoo bundle identifier.")
            executable = path / "Contents/MacOS" / info["CFBundleExecutable"]
            for arch in run(["/usr/bin/lipo", "-archs", executable]).split():
                display = run(["/usr/bin/codesign", "--display", "--verbose=4", "--architecture", arch, path])
                if not re.search(r"^CodeDirectory .*flags=.*\bruntime\b", display, re.MULTILINE):
                    raise RuntimeError("Every executable architecture must enable Hardened Runtime.")
        with tempfile.TemporaryDirectory(prefix="keywoo-signed-certificate-") as directory:
            prefix = Path(directory) / "cert-"
            run(["/usr/bin/codesign", "--display", "--extract-certificates=" + str(prefix), path])
            leaf = Path(str(prefix) + "0")
            if not leaf.is_file() or hashlib.sha1(leaf.read_bytes()).hexdigest().upper() != self.fingerprint:
                raise RuntimeError("The signed artifact does not use the pinned Developer ID certificate.")
        return {"signing": "developer-id", "developerIDSigned": True, "certificateSHA1": self.fingerprint,
                "teamID": self.team, "secureTimestamp": True, "hardenedRuntime": application}

    def sign(self, path: Path, *, application=True):
        self.check()
        run(["/usr/bin/codesign", "--force", "--sign", self.fingerprint, *self.keychain_arguments,
             "--timestamp", *(["--options", "runtime", "--identifier", IDENTIFIER] if application else []), path], timeout=180)
        return self.verify(path, application=application)


def notarization_authentication():
    profile = os.environ.get("KEYWOO_NOTARY_KEYCHAIN_PROFILE")
    if profile:
        return ["--keychain-profile", profile]
    key = os.environ.get("KEYWOO_NOTARY_KEY_PATH", "")
    key_id = os.environ.get("KEYWOO_NOTARY_KEY_ID", "")
    issuer = os.environ.get("KEYWOO_NOTARY_ISSUER_ID", "")
    try:
        valid_issuer = str(uuid.UUID(issuer)) == issuer.lower()
    except ValueError:
        valid_issuer = False
    if not key or not re.fullmatch(r"[A-Z0-9]{10}", key_id) or not valid_issuer:
        raise RuntimeError("Configure a notarytool Keychain profile or the App Store Connect team API key, key ID and issuer ID.")
    path = Path(key).resolve(strict=True)
    if not path.is_file() or path.stat().st_mode & 0o077:
        raise RuntimeError("The App Store Connect API key must be an owner-only file.")
    return ["--key", str(path), "--key-id", key_id, "--issuer", issuer]


def notarize(artifact: Path, report: Path):
    authentication = notarization_authentication()
    report.parent.mkdir(parents=True, exist_ok=True)
    # notarytool --wait returns JSON on rejection as well. Persist its status
    # before raising, so authentication/transient/rejection errors are distinct.
    command = ["xcrun", "notarytool", "submit", str(artifact), *authentication,
               "--wait", "--timeout", "30m", "--output-format", "json"]
    result = subprocess.run(command, capture_output=True, text=True, timeout=1900)
    try:
        status = json.loads(result.stdout)
    except ValueError as error:
        raise RuntimeError("notarytool did not return a JSON submission report. Check authentication and network access.") from error
    report.write_text(json.dumps(status, indent=2) + "\n")
    submission_id = status.get("id")
    if submission_id and status.get("status") in ("Accepted", "Invalid", "Rejected"):
        log = report.with_name(report.stem + "-log.json")
        run(["xcrun", "notarytool", "log", submission_id, *authentication, log], timeout=90)
    if result.returncode or status.get("status") != "Accepted":
        raise RuntimeError(f"Apple notarization is not accepted. See {report}.")
    return {"submissionID": submission_id, "status": "Accepted"}


def staple_and_verify(path: Path, *, application=True):
    run(["xcrun", "stapler", "staple", path], timeout=180)
    run(["xcrun", "stapler", "validate", path])
    assessment = ["/usr/sbin/spctl", "--assess", "--ignore-cache", "--no-cache", "--verbose=4",
                  "--type", "execute" if application else "open"]
    if not application:
        assessment += ["--context", "context:primary-signature"]
    run([*assessment, path])
    return {"ticketStapled": True, "ticketValidated": True, "gatekeeperAccepted": True}
