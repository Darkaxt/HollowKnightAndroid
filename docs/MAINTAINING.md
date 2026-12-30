# Maintaining Dual Souls

What a maintainer needs beyond the dev loop in [COPILOT.md](../COPILOT.md): release checks, upstream merges, and testing on a real two-screen device. Status and open work live in the GitHub issues, not here.

## Release checks

`master` and `reset/lean-core` point at the same commit. Releasing itself is described in COPILOT.md. Around it:

0. `python tools/ci/parity.py check` passes (see below).
1. Compile both patch assemblies against the real game assemblies locally. CI cannot do this, because the game DLLs are licensed and never leave the maintainer's machine.
2. Run the launcher unit tests (`:app:testDebugUnitTest`). Host tests for the shared C# code are in `tools/shared-patches-tests`; CI does not compile that project. Any new Unity member used by the shared or Silksong shell code needs a stub in its fixtures (for example `SilksongShellEngineFixture.cs`). Code inside `#if UNITY_ANDROID && !UNITY_EDITOR` cannot be host-tested, so keep testable logic in separate Unity-free files.
3. Bump `VERSION`, push, and run **Release APK** with `dry_run=true`. Download the APK by artifact name (`gh run download <run> -n DualSouls-<VERSION>.apk`); without `-n`, gh also tries a Docker build record and fails.
4. Check the certificate with `apksigner verify --print-certs` against the signer pinned in `release.yml`, and the version with `aapt2 dump badging`.
5. Validate that APK on the device, then run the workflow with `dry_run=false`, check the published APK the same way, and write the notes with `gh release edit --notes-file`.

If the publish job says "Artifact not found" right after a successful upload, `gh run rerun --failed` fixes it. `gh run watch ... | tail` hides the exit status, so check the status separately.

The title-card logos are generated from `docs/ui-source/steamgriddb` with `tools/title-logos/make_logo_art.py` (needs Pillow).

## Parity between the two games

A feature that both games can have works the same in both, in the same release. `docs/parity/` is the record: every feature with its source files, and under it a check for each behaviour that can work or fail on its own, with what was seen in each game and in which build. The release workflow refuses to publish while a check is unsettled.

- `python tools/ci/parity.py check` lists what is not settled. Every file that ends up in the app has to be named by a feature, and every row of the Mods menus and every action of the test commands by a check (`skin=list`; a bare `inv` is the command by itself). A check of both games names what both have, or as a pair what Hollow Knight has and what answers to it in Silksong: `charm=equip|crest=equip`. A row that both games have offers the same values in both. The actions come from the help text of each game, which has to list exactly the words its code compares with, so write a new action there: `command [action|action <argument>]`.
- Every change, fix and upstream merge gets an answer for both games before it is written: mirrored, adapted to how the other game works, or not applicable with the reason. Good reasons: there is nothing in the other game it could apply to, it already behaves that way (name where), or the game or platform cannot do it (say what was checked). "Upstream did not touch it" is not one. Write the answer in the issue or the commit message.
- The counterpart ships in the same release. Then watch each check on the device in both games and enter it, one line per check: `parity.py seen hollow-knight <commit of the build> < lines`, a line being `feature/check: what was seen`. The commit is that of the installed build, not the newest one.
- When a feature's files change, or a file whose classes they use, all its checks have to be seen again. The gate finds the used files by itself, one step from the files that the record names. A file that only hands something over at the start, as the folder of the saves or the host of the lower screen, is not found that way: name it in the `sources` of what depends on it. The same goes for what starts, ticks or draws a feature without the feature knowing it. Where the change cannot affect what a check says, read it and then say why for that check: `parity.py still-holds "<reason>" <feature/check> ...`. That ends with the next change.
- What only one game has carries its reason, and `parity.py reviewed <commit> <feature/check> ...` says that the reason was compared with the files of that commit. A change in one of the feature's files asks for it again.
- Both kinds of entry count only for the check as it was: a new name, other rows, commands or values, or another reason end them. A feature also names the files that decide over it from outside, such as the launcher for cloud saves.
- `only_in` is for what the other game has nothing like, such as crests. "Not written yet" is not a reason. `looked_at` says what was looked at, and in which version of the other game: a new version of it has to be looked at again.
- Upstream changes are nearly always Silksong only: compare each with Hollow Knight as part of the merge.
- The brief for the audit before a release names the features whose checks changed.

The workflow also refuses a commit whose build number (the number of commits) is not above that of every published release, and a version that is no step forward: all four numbers count as numbers (`2.5.0.100` comes after `2.5.0.99`), and the first release on a newer upstream release ends in `.1`. `tools/ci/publish_release.py` puts the tag on the commit that was built, even if the branch has moved on meanwhile.

## Merging upstream

- Read the whole incoming range, then review how it interacts with both games. Shared features must behave the same in Hollow Knight and Silksong.
- Keep the fork's choices: the pinned, content-addressed `UnityToolchainRegistry` (never an unpinned engine download), Logs only on the home screen (plus the small row on the setup screen: a port that stops early never reaches the home screen), and neutral cloud-save labels.
- Merging a newer upstream release sets `VERSION` to that release and `.1`: upstream `vA.B.C` gives `A.B.C.1`. Nothing checks that the first three numbers are the newest upstream release in the history, because the upstream tags are not on the server. Look it up in a checkout that has them: `git tag --merged HEAD --sort=-v:refname | grep -E '^v[0-9]+[.][0-9]+[.][0-9]+$' | head -1`.
- Upstream commit messages such as "Fixes #33" close the issue with that number in this fork. Check for wrongly closed issues after every merge push.
- A new Silksong engine version needs a compile-authority file in `tools/ci/evidence/`.

### Game versions

- Hollow Knight: only 1.5.12620 has a profile. Other builds fail in bundle surgery with `FILE_HASH_MISMATCH`.
- Silksong: 1.1.33502 is the build we test; 1.0.29980 still ports and is compiled and woven for every release. Another build still ports when its Unity version has a registered engine. `BridgeSilksongNormalDeath` (skin rotation on death) must reproduce known bytes on 1.0.29980; on any other `Assembly-CSharp.dll` it is injected when the shape of `HeroController.Die` still matches, and otherwise skipped with a `WARNING` in the launcher log. If the mods woven afterwards break it, the game is staged again without it. An optional feature must never stop a port.
- `docs/parity/index.json` names the version of each game that evidence is about. What was seen in an earlier version of the game is entered with `--game-version` and counts only with `still-holds --earlier-game`, whose reason says that the row's code and the game's methods it uses are the same in both versions.
- Fully supporting a new Silksong version means updating the pins in that step, the engine registry, `SilksongProfile` and the skin catalog. `tools/ci/compile_receipt.py` and `tools/silksong-patches/check.ps1` pin the SHA-256 of `BridgeSilksongNormalDeath.cs`: update both after every edit to it.

## The in-game command channel

Both games poll for commands twice a second, so a device check does not need to navigate menus. They also do so without a second display and with "Dual screen" switched off. In both cases there are no lower pages, and `tab` answers `error no shell`. Only with the switch off are the other commands for the lower screen refused too: `companion`, and in Hollow Knight `tabart` and `hudfit`. Without a second display `companion` still takes the choice, for when one is connected.

- Write the commands, one per line, to a temporary file in the app's external files directory and rename it to `dualsouls-cmd.txt`. The rename stops a half-written file from being read. Replies are appended to `dualsouls-cmd.out`.
- `help` lists the commands of that game, and `report` returns everything a normal check needs: state, lower-screen panes, player, mods, skins, frame pacing and recent Unity errors. Panes are built lazily, so open each one with `tab <id>` before `report`.
- A sleeping display pauses the game. Commands then queue silently, which looks like a hang: wake the display first.
- `newgame <slot>` refuses a slot that is in use, and `companion <0|1>` does what L3 and R3 together do: it switches the lower pages off and on. With a plugin that has a settings window, the sticks open that window instead.
- `files/dualscreen_v2` holds runtime layout knobs (`key=value`). Delete it after a test.

Useful details:

| Goal | How |
| --- | --- |
| Skins menu | `skin row N` submits the row (cycles MODE or SPRITES, toggles a pack). `skin left N` and `skin right N` act on row N: 0 is MODE, 1 is SPRITES. MODE stays OFF until a pack is selected |
| Change player data | `pdset`, then `travel`, then `mapsetup` for Silksong's map: room state only updates when a room is entered |
| Silksong Tools pane | `inv next Tools`, then `inv send BUTTON PRESSED`; `inv send CLOSE` closes it |
| Same-named objects | `fsm ... <object>#n` picks the n-th one |
| Silksong mods | `mod` needs a loaded save; it fails on the title screen |
| Check a Silksong cheat | `mod unlimited_silk on`, then `report` shows `silk=9` |
| Equip a Silksong tool | `pdset atBench true`, `crest tools all` for the names, `crest unlock <tool>`, `crest equip <slot> <tool>` |
| Hollow Knight Charms page | `inv next CHARMS`, `inv send BUTTON PRESSED`, then `inv charms` reads it as it is drawn; `charm` says what the save has |
| Hollow Knight map and Equipment pane | `inv send OPEN INVENTORY MAP`, then `fsm goto Inventory\|Inventory Control\|Next Inv`; `inv send INVENTORY CANCEL` closes it |
| Lower tab icons (Hollow Knight) | `tabart set <lo> <hi> <minKept>` retunes them live |

## Device testing

- Test with disposable saves. The commands change whichever save is loaded and protect no slot, so never run them on a save someone wants to keep. Commands that change a save also mark it as played with tools, and a marked save is not uploaded by itself. Hollow Knight saves are in the files root (`user2*`), Silksong's in `files/default`. Hollow Knight only writes a save at a bench or on quitting, so a force-stopped session looks like a lost save.
- First run: choose the language, then confirm. Plain key events are ignored on that screen; tap it.
- Injected key presses are often too short for the games' menus. Use `adb shell input keyevent --longpress`.
- `input -d <display id> tap` touches the lower screen; `input tap` without a display reaches only the upper one. For two fingers, write the events to the touch device with `sendevent`; an interrupted two-finger touch and Back right after a lower touch are worth repeating after every touch or display change.
- Silksong's opening scene refuses to pause until Hornet's first Bind. `travel Tut_01 right1` gets past it.
- Folder picker: the storage root and Download itself cannot be selected, only folders inside them. Scroll the target up before tapping, because the "Use this folder" bar covers the bottom of the list.
- `adb push` cannot create folders under `Android/data`: push to shared storage, then copy with `adb shell cp`.
- A device-side sampler must be started with `setsid nohup sh ... </dev/null >/dev/null 2>&1 &`, or it dies with the adb command.
- A first port downloads the Unity engine (about 640 MB) and takes 20 to 25 minutes. A version bump forces a full conversion again. "Reset and re-port" keeps saves but resets game settings.
- Clear build cache must leave both games Ready and playable.

## Game behaviour worth knowing

- Loading a room with an empty `EntryGateName` leaves the hero frozen without input. Recall points and save states use the `dreamGate` entry instead.
- `HeroController.playerData` is only refreshed in Start and Respawn. Set it after an in-game `SetLoadedGameData`.
- `PlayerData.profileID` is 0 in a new Hollow Knight game until its first save. Key per-slot data on `GameManager.profileID`.
- Hornet's moves are drawn from the inherited `Knight` collection, not from one named after her.
- Silksong serializes the live `PlayerData` asynchronously after `SaveGame`. Cheat values are therefore removed from a clone in the `SaveGameData` constructor, never from the live object.
- `MenuSelectable` hides its markers at the end of any frame in which something else is selected. To light a button again, call its `OnSelect` directly; do not deselect and reselect.
- `GetComponentInParent` skips inactive parents unless called with `true`.
- Hollow Knight's ambient rumble keeps running while its state machine's flag is set. Clear the flag; `StopRumble` alone is not enough.
- Porting moves large files instead of copying them where it can: a multi-gigabyte copy inside the app stalls storage long enough for Android to kill other apps.
