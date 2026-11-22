#!/usr/bin/env python3
"""Import CI-only Apple credentials into a disposable runner keychain.

All private files live in RUNNER_TEMP. This script never changes a developer's
login keychain and never writes secret material into the checked-out repository.
"""
import argparse
import base64
import json
import os
from pathlib import Path
import secrets
import shlex
import shutil
import subprocess
import sys


def tool(arguments):
    result = subprocess.run([str(value) for value in arguments], capture_output=True)
    if result.returncode:
        raise RuntimeError(f"{Path(str(arguments[0])).name} could not prepare the disposable signing keychain.")
    return result.stdout.decode("utf-8")


def location():
    if os.environ.get("GITHUB_ACTIONS") != "true" or not os.environ.get("RUNNER_TEMP"):
        raise RuntimeError("Credential import is restricted to an ephemeral GitHub Actions runner.")
    temporary = Path(os.environ["RUNNER_TEMP"]).resolve()
    directory = Path(os.environ["KEYWOO_SIGNING_TEMP_DIR"]).resolve()
    if not directory.is_relative_to(temporary) or directory == temporary:
        raise RuntimeError("Signing files must live inside a dedicated RUNNER_TEMP subdirectory.")
    return directory


def cleanup(directory):
    keychain = directory / "keywoo-release.keychain-db"
    try:
        try:
            if keychain.exists():
                current = shlex.split(tool(["/usr/bin/security", "list-keychains", "-d", "user"]))
                if str(keychain) in current:
                    tool(["/usr/bin/security", "list-keychains", "-d", "user", "-s",
                          *[path for path in current if path != str(keychain)]])
        finally:
            if keychain.exists():
                tool(["/usr/bin/security", "delete-keychain", keychain])
    finally:
        if directory.exists():
            shutil.rmtree(directory)


def prepare(directory):
    directory.mkdir(mode=0o700, parents=True, exist_ok=True)
    directory.chmod(0o700)
    keychain = directory / "keywoo-release.keychain-db"
    if keychain.exists():
        raise RuntimeError("Use a fresh signing directory for every workflow run.")
    required = ["KEYWOO_DEVELOPER_ID_P12_BASE64", "KEYWOO_DEVELOPER_ID_P12_PASSWORD", "KEYWOO_NOTARY_KEY_BASE64"]
    if any(not os.environ.get(name) for name in required):
        raise RuntimeError("Configure the Developer ID P12, its password and the App Store Connect team API key in release-signing secrets.")
    certificate = directory / "developer-id.p12"
    api_key = directory / "notary-key.p8"
    password = secrets.token_urlsafe(36)
    try:
        for name, path in ((required[0], certificate), (required[2], api_key)):
            # A base64 secret may include line breaks when copied from the
            # native base64 tool. Whitespace is outside this alphabet.
            content = base64.b64decode("".join(os.environ[name].split()), validate=True)
            descriptor = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            with os.fdopen(descriptor, "wb") as output:
                output.write(content)
        tool(["/usr/bin/security", "create-keychain", "-p", password, keychain])
        tool(["/usr/bin/security", "set-keychain-settings", "-lut", "21600", keychain])
        tool(["/usr/bin/security", "unlock-keychain", "-p", password, keychain])
        tool(["/usr/bin/security", "import", certificate, "-k", keychain,
              "-P", os.environ["KEYWOO_DEVELOPER_ID_P12_PASSWORD"], "-T", "/usr/bin/codesign"])
        tool(["/usr/bin/security", "set-key-partition-list", "-S", "apple-tool:,apple:,codesign:",
              "-s", "-k", password, keychain])
        # codesign locates intermediate certificates through the search list
        # even when --keychain explicitly selects the private-key identity.
        current = shlex.split(tool(["/usr/bin/security", "list-keychains", "-d", "user"]))
        if str(keychain) not in current:
            tool(["/usr/bin/security", "list-keychains", "-d", "user", "-s", *current, keychain])
        certificate.unlink()
        with Path(os.environ["GITHUB_ENV"]).open("a") as output:
            output.write(f"KEYWOO_DEVELOPER_ID_KEYCHAIN={keychain}\nKEYWOO_NOTARY_KEY_PATH={api_key}\n")
    except Exception:
        cleanup(directory)
        raise
    print(json.dumps({"temporaryKeychainReady": True, "notaryKeyReady": True}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cleanup", action="store_true")
    args = parser.parse_args()
    try:
        directory = location()
        cleanup(directory) if args.cleanup else prepare(directory)
    except Exception as error:
        print(f"Signing credential preparation failed: {error}", file=sys.stderr)
        sys.exit(1)
