# Preparing signed Cockpit packages

Use a clean trusted release checkout. Check the version in Directory.Build.props,
web/package.json, the translated release notes and SECURITY.md. Run the
project's locked restore and runtime verification with the pinned SDK before
preparing a release. The packaging workstation also needs Node.js 24, the
pinned npm version, Python 3.10+, tar and OpenSSH with SSH signature support.

## Build and sign

Run the following command at the repository root in an interactive terminal.
Choose a new output directory. Keep the private Ed25519 key and its matching
public file outside the repository. OpenSSH prompts for the passphrase.

    python tools/release_packages.py all artifacts/release-1.4.0 --key /absolute/path/to/release-key

For separate build and signing stages, run the following in order. Review
the files and retain control of the output directory between stages.

    python tools/release_packages.py build artifacts/release-1.4.0
    python tools/release_packages.py sign artifacts/release-1.4.0 --key /absolute/path/to/release-key
    python tools/release_packages.py verify artifacts/release-1.4.0

The build runs installer tests, checks translations, runs .NET tests and builds
three self-contained packages using the RID-specific lockfiles. The signing
step sends the three archives and their three application manifests to one
OpenSSH process. Verification uses the same pinned public key as the launcher.
The signature over the compressed archive covers setup and service scripts.
The second signature covers PACKAGE-INFO.txt and every file below app/.
Verification regenerates the canonical manifest from the extracted files.

## Publication checklist

- Check the release notes, source tag, license notices, test results and
  SHA256SUMS.txt. Verify all nine files in the checksum list. Include the
  corresponding source at the documented tag.
- Prepare all three archives, six detached signatures and SHA256SUMS.txt
  together. Keep the asset names unchanged. The launchers request GitHub's
  latest stable release. Do not mark an incomplete release as latest.
- Keep keys, local reports, credentials and extracted working directories
  out of release assets. The release command never pushes or publishes.
- Verify downloads with a fresh launcher after publication. An earlier
  release without these assets cannot serve the package installer.

## Maintaining the launcher

Edit installation/release_client.py or tools/render_bootstrap.py and run
the following commands. The generated scripts are standalone downloads.

    python tools/render_bootstrap.py
    python tools/render_bootstrap.py --check

Key rotation requires an independently verified new public key, its matching
fingerprint, updated launchers and explicit operator approval on each existing
installation. Follow the [update guide](UPDATE.md).
