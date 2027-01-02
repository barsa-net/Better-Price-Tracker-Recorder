# About this fork

This is an unofficial fork of [Better Price Tracker Recorder](https://github.com/darnast-dev/Better-Price-Tracker-Recorder) by Darnast. It adds the option to read prices and sales from Home Ledger, a home server that records markets on an always-on Linux machine. The recorder asks that server first, and Auction House for what the server cannot give. Home Ledger is a separate program with its own repository, and its README covers the installation.

## Versions

A build is named after the original version it is based on, plus a revision of this fork: `3.0.0-home.3` is the third build on top of the original 3.0.0.

- The original version stays in the original's files. Do not change it there.
- The revision is `HomeRevision` in [Fork.cs](companion/BetterPriceTracker/Fork.cs). Raise it for every build you install. Windows refuses a different build with the same revision.
- Windows Installer compares three plain numbers, so Windows Settings shows `3.0.0-home.3` as 3.0.3, and `3.0.1-home.1` as 3.0.101.
- From `3.0.0-home.1`, the recorder reads `/api/m/HOUSE/latest` and `/api/m/HOUSE/day/DATE` of Home Ledger, which are the same as at [Auction House](https://auctionhouse.tk.gg/data/). There is no protocol number. Home Ledger needs a version with these addresses, from January 2027. With an older one, **Test** says so and the PC downloads directly.
- `2.6.0-home.7` to `2.6.0-home.9` use protocol 3 of Home Ledger, below `/v1`. Older ones need `bpt-server`, which this repository had until then.
- Like the original 3.0.0, this version starts a new price history and needs the addon 3.0.0 or later. Earlier archives stay on disk.

## Next to the official recorder

| | Official | This fork |
| --- | --- | --- |
| Name in Windows | Better Price Tracker Recorder | Better Price Tracker Recorder Home |
| Folder in `%LOCALAPPDATA%\Programs` | Better Price Tracker | Better Price Tracker Home |
| Settings and history | `%LOCALAPPDATA%\Darnast\BetterPriceTracker` | The same folder |

Neither installer replaces or removes the other. Both recorders use the same settings, and only one can run at a time. They also share the history if the official one is 3.0.0 or later. An official 2.x does not start once this version has written its import, so update or remove it. Use Start at Windows sign-in in one of them only. When you turn it on in this fork, it offers to replace the official shortcut.

The names and codes are in [tools/fork.py](tools/fork.py).

## Update from the original

Commit your work first. The first command is needed once.

```sh
git remote add upstream https://github.com/darnast-dev/Better-Price-Tracker-Recorder.git
git fetch upstream
git merge -X renormalize upstream/main
```

Up to 2.6.0, the original stored some files with Windows line endings. Keep `-X renormalize` in case that happens again: without it, such files conflict as a whole.

Then set `HomeRevision` back to 1, build the installer and run the checks:

```powershell
python tools/build_recorder.py --build
python tests/inspect_msi.py
```

`inspect_msi.py` runs the original's own checks on this fork's installer. It fails if a merge brings in a code, or a name with `Darnast` in it, that the fork does not replace yet.

In `Sync.cs`, the fork only adds the check for `HttpStatusCode.NotModified` to `Download`. Without it, the original 3.0.0 reports an unexpected response when there is no new snapshot. Drop the fork's line when the original has a fix.

## Working on it

- The code must stay valid C# 5, for the compiler that comes with Windows.
- To test the recorder against real Home Ledger servers with synthetic providers, build it, then run this in the Home Ledger repository:

  ```powershell
  $env:LEDGER_TEST_CLIENT = "C:\path\to\this\repository\dist\RecorderTest3.exe"; go test -count=1 -run TestClient -v ./internal/server
  ```

  The session is `TestHomeServer` in [homeserver.cs](tests/homeserver.cs). The build runs the other checks of that file, `HomeServerTests`, against a synthetic server.
- Prefer new files over changes to the original's lines. That keeps merges simple.
- The green book icon is Darnast's own artwork. The [licence note](companion/BetterPriceTracker/README.txt) allows it in personal builds. Replace it before you give builds of this fork to others.
