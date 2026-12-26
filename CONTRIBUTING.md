# Contributing to Better Price Tracker Recorder

For an incorrect price, missing hour or setup issue, [open an issue](https://github.com/darnast-dev/Better-Price-Tracker-Recorder/issues) with the recorder version, market, item ID if relevant, expected result and what happened. Check the in-game import time with `/bpt status` first.

Keep usernames, local paths, screenshots with account details, settings and real price archives out of reports. For a security concern, use GitHub's private vulnerability reporting option when available. Avoid posting sensitive details in public issues.

## Pull requests

- Start from `main` and keep each change focused. Include a synthetic regression case when fixing a bug.
- Run the [Windows build and installer checks](README.md#build-from-source). Tell reviewers which tests passed and which checks still need Windows or WoW.
- For setup changes, the optional command `python tests/windows_upgrade.py` exercises the wizard on an interactive Windows desktop with a temporary profile. Historical upgrade tests additionally require a compatible 2.4.0 source tree, its original ZIP and the 2.5.0 Portable ZIP, in that order. The default tests require none of these.
- Keep provider request limits, user opt-in for startup, market separation and existing player archives intact. Use fixtures for tests and avoid live network requests.
- Submit original work you can share under the [MIT licence](LICENSE). Preserve third-party notices. Keep generated installers, debugging symbols, personal paths and real data out of commits.

## Releases

The maintainer assigns versions. Preserve the MSI UpgradeCode and existing component identities, assign a new ProductCode per version, and update version checks and player guidance together. Keep the original 2.6.0 verification test available for that snapshot.

Only matching new version tags in the official repository are intended to produce releases. Pull requests run build and installer tests without release permissions. Before distributing a release, verify the published installer, checksum and attestation, and use the same installer bytes for the download site.
