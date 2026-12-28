# Maintaining Dual Souls

What a maintainer needs beyond the dev loop in [COPILOT.md](../COPILOT.md): release checks, upstream merges, and testing on a real two-screen device. Status and open work live in the GitHub issues, not here.

## Release checks

`master` and `reset/lean-core` point at the same commit. Releasing itself is described in COPILOT.md. Around it:

0. `python tools/ci/parity.py check` passes (see below).
1. Compile both patch assemblies against the real game assemblies locally. CI cannot do this, because the game DLLs are licensed and never leave the maintainer's machine.
2. Run the launcher unit tests (`:app:testDebugUnitTest`). Host tests for the shared C# code are in `tools/shared-patches-tests`; CI does not compile that project. Any new Unity member used by the shared or Silksong shell code needs a stub in its fixtures (for example `SilksongShellEngineFixture.cs`). Code inside `#if UNITY_ANDROID && !UNITY_EDITOR` cannot be host-tested, so keep testable logic in separate Unity-free files.
3. Bump `VERSION`, push, and run **Release APK** with `dry_run=true`. Download the APK by artifact name (`gh run download <run> -n DualSouls-X.Y.Z.apk`); without `-n`, gh also tries a Docker build record and fails.
4. Check the certificate with `apksigner verify --print-certs` against the signer pinned in `release.yml`, and the version with `aapt2 dump badging`.
5. Validate that APK on the device, then run the workflow with `dry_run=false`, check the published APK the same way, and write the notes with `gh release edit --notes-file`.

If the publish job says "Artifact not found" right after a successful upload, `gh run rerun --failed` fixes it. `gh run watch ... | tail` hides the exit status, so check the status separately.

The title-card logos are generated from `docs/ui-source/steamgriddb` with `tools/title-logos/make_logo_art.py` (needs Pillow).

## Parity between the two games

A feature that both games can have works the same in both, in the same release. `docs/parity.json` is the record: every feature with its source files, and what was seen of it in each game. The release workflow refuses to publish while a feature is unsettled.

- `python tools/ci/parity.py check` lists what is not settled. A changed source file makes the evidence of its feature stale, and a new source file has to be named by a feature.
- Every change, fix and upstream merge gets an answer for both games before it is written: mirrored, adapted to how the other game works, or not applicable with the reason. Good reasons: there is nothing in the other game it could apply to, it already behaves that way (name where), or the game or platform cannot do it (say what was checked). "Upstream did not touch it" is not one. Write the answer in the issue or the commit message.
- The counterpart ships in the same release. Then check the feature in both games on the device, replace its `verified` texts (what was seen, on which build) and run `parity.py settle <id>`. Never settle a feature whose texts still describe an older check, unless you looked at the change and it cannot affect what they say; then say that in the text.
- `only_in` is for features that the other game has no counterpart of, such as crests. "Not written yet" is not a reason. `looked_at` says what was checked in the other game.
- Upstream changes are nearly always Silksong only: compare each with Hollow Knight as part of the merge.
- The brief for the audit before a release names the features whose entries changed.

## Merging upstream

- Read the whole incoming range, then review how it interacts with both games. Shared features must behave the same in Hollow Knight and Silksong.
- Keep the fork's choices: the pinned, content-addressed `UnityToolchainRegistry` (never an unpinned engine download), Logs only on the home screen (plus the small row on the setup screen: a port that stops early never reaches the home screen), and neutral cloud-save labels.
- Upstream commit messages such as "Fixes #33" close the issue with that number in this fork. Check for wrongly closed issues after every merge push.
- A new Silksong engine version needs a compile-authority file in `tools/ci/evidence/`.

### Game versions

- Hollow Knight: only 1.5.12620 has a profile. Other builds fail in bundle surgery with `FILE_HASH_MISMATCH`.
- Silksong: 1.0.29980 is the build we test. Another build still ports when its Unity version has a registered engine. `BridgeSilksongNormalDeath` (skin rotation on death) must reproduce known bytes on 1.0.29980; on any other `Assembly-CSharp.dll` it is injected when the shape of `HeroController.Die` still matches, and otherwise skipped with a `WARNING` in the launcher log. If the mods woven afterwards break it, the game is staged again without it. An optional feature must never stop a port.
- Fully supporting a new Silksong version means updating the pins in that step, the engine registry, `SilksongProfile` and the skin catalog. `tools/ci/compile_receipt.py` and `tools/silksong-patches/check.ps1` pin the SHA-256 of `BridgeSilksongNormalDeath.cs`: update both after every edit to it.

## The in-game command channel

Both games poll for commands twice a second, so a device check does not need to navigate menus.

- Write the commands, one per line, to a temporary file in the app's external files directory and rename it to `dualsouls-cmd.txt`. The rename stops a half-written file from being read. Replies are appended to `dualsouls-cmd.out`.
- `help` lists the commands of that game, and `report` returns everything a normal check needs: state, lower-screen panes, player, mods, skins, frame pacing and recent Unity errors. Panes are built lazily, so open each one with `tab <id>` before `report`.
- A sleeping display pauses the game. Commands then queue silently, which looks like a hang: wake the display first.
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
| Hollow Knight map and Equipment pane | `inv send OPEN INVENTORY MAP`, then `fsm goto Inventory\|Inventory Control\|Next Inv`; `inv send INVENTORY CANCEL` closes it |
| Lower tab icons (Hollow Knight) | `tabart set <lo> <hi> <minKept>` retunes them live |

## Device testing

- Test with disposable saves. The commands change whichever save is loaded and protect no slot, so never run them on a save someone wants to keep. Hollow Knight saves are in the files root (`user2*`), Silksong's in `files/default`. Hollow Knight only writes a save at a bench or on quitting, so a force-stopped session looks like a lost save.
- First run: choose the language, then confirm. Plain key events are ignored on that screen; tap it.
- Injected key presses are often too short for the games' menus. Use `adb shell input keyevent --longpress`.
- `input tap` cannot make a real touch on the lower screen or a two-finger one. Write the events to its touch device with `sendevent`; an interrupted two-finger touch and Back right after a lower touch are worth repeating after every touch or display change.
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
