# About this fork

This is an unofficial fork of [Better Price Tracker Recorder](https://github.com/darnast-dev/Better-Price-Tracker-Recorder) by Darnast. It adds the option to read prices and sales from Home Ledger, a home server that records markets on an always-on Linux machine. Home Ledger is a separate program with its own repository, and its README covers the installation.

## Versions

A build is named after the original version it is based on, plus a revision of this fork: `2.6.0-home.3` is the third build on top of the original 2.6.0.

- The original version stays in the original's files. Do not change it there.
- The revision is `HomeRevision` in [Fork.cs](companion/BetterPriceTracker/Fork.cs). Raise it for every build you install. Windows refuses a different build with the same revision.
- Windows Installer compares three plain numbers, so Windows Settings shows `2.6.0-home.3` as 2.6.3, and `2.6.1-home.1` as 2.6.101.
- The recorder and Home Ledger compare a separate protocol number, now 3. The recorder has it as `ServerProtocol` in [HomeServer.cs](companion/BetterPriceTracker/HomeServer.cs), next to the fixed texts of that protocol. If the numbers differ, **Test** says so and the PC downloads directly.
- Up to `2.6.0-home.6`, this repository had a server of its own, `bpt-server` with protocol 2. Later recorders do not work with it.

## Next to the official recorder

| | Official | This fork |
| --- | --- | --- |
| Name in Windows | Better Price Tracker Recorder | Better Price Tracker Recorder Home |
| Folder in `%LOCALAPPDATA%\Programs` | Better Price Tracker | Better Price Tracker Home |
| Settings and history | `%LOCALAPPDATA%\Darnast\BetterPriceTracker` | The same folder |

Neither installer replaces or removes the other. Both recorders use the same settings and history, and only one can run at a time. Use Start at Windows sign-in in one of them only. When you turn it on in this fork, it offers to replace the official shortcut.

The names and codes are in [tools/fork.py](tools/fork.py).

## Update from the original

Commit your work first. The first command is needed once.

```sh
git remote add upstream https://github.com/darnast-dev/Better-Price-Tracker-Recorder.git
git fetch upstream
git merge -X renormalize upstream/main
```

`-X renormalize` matters: the original stores some files with Windows line endings, and without it those files conflict as a whole.

Then set `HomeRevision` back to 1, build the installer and run the checks:

```powershell
python tools/build_recorder.py --build
python tests/inspect_msi.py
```

`inspect_msi.py` runs the original's own checks on this fork's installer. It fails if a merge brings in a name or code that the fork does not replace yet.

## Working on it

- The code must stay valid C# 5, for the compiler that comes with Windows.
- To test the recorder against real Home Ledger servers with synthetic providers, build it, then run this in the Home Ledger repository:

  ```powershell
  $env:LEDGER_TEST_CLIENT = "C:\path\to\this\repository\dist\RecorderTest2.exe"; go test -count=1 -run TestClient -v ./internal/server
  ```

  The session is `TestHomeServer` in [homeserver.cs](tests/homeserver.cs).
- Prefer new files over changes to the original's lines. That keeps merges simple.
- The green book icon is Darnast's own artwork. The [licence note](companion/BetterPriceTracker/README.txt) allows it in personal builds. Replace it before you give builds of this fork to others.
