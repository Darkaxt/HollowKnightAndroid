# What Hallownest Vocalized offers

The list behind [the voices specification](2026-12-28-voices.md). One row for everything a player can hear, set or see in the original.

**Original:** Hallownest Vocalized for Hollow Knight on PC.

- Code read: `Hallownest-Vocalized/Hallownest-Vocalized` at `eb09fbe` (MIT) and `Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader` at `acdd3cb`; room effects from `Hallownest-Vocalized/HKVocals-Unity`.
- Files players have: `HKVocal.zip` 0.0.1.3 (theme, credits, pictures) and `Hallownest-Vocalized-AudioLoader.zip` 0.0.1.2 (the recordings, 319,579,769 bytes, SHA-256 `477617257bbe705007a4cbe3fdd7852df42258d82946dea0f98a51d34f653c28`).
- The original was read, not run: it needs the PC modding API, which our build of the game cannot load. Features the source switches off are listed at the end.

- The code read is newer than the files players have. Only in the code, not in a release: the rule of row 47, several sources of recordings with priorities (row 62), selecting the menu style only once (row 53) and one of the room effects.

"Req" is the requirement in the specification that covers the row.

## Hearing the recordings

| # | What the original does | Req |
| --- | --- | --- |
| 1 | Plays the recording of each dialogue page when the page appears: `<conversation>_<page-1>`, for every character | V3 |
| 2 | Stops it when the text is hidden; a new page replaces the old recording. In the middle of a two-part conversation (`Use Stop` is off in the box's "Dialogue Page Control") the text is hidden but the recording goes on | V3 |
| 3 | Skips the first 0.6 s of a recording on the first page and 0.75 s on later pages | V3 |
| 4 | Lore tablets and inspect texts, through the same dialogue box | V3 |
| 5 | Jinn's offer, which is not shown as a normal page (`JINN_OFFER_TALK_0`) | V4 |
| 6 | Jiji's dream line in her own room (`DREAM_JIJI_n`) | V4 |
| 7 | Seven warrior graves: another recording before the Dream Nail is owned (`_ALT_0`) | V4 |
| 8 | White Defender's two outro lines | V4 |
| 9 | Dreaming grubs: a fixed voice per room (42 rooms), and a random one of three for those in the Collector's room | V4 |
| 10 | Opening poem, 1.164 s into the first cutscene; the next cutscene waits for it | V5 |
| 11 | Skipping the opening stops the poem; with Scroll Lock on, the opening cannot be skipped | V5, V12 |
| 12 | Elderbug's introduction, a separate recording when it follows his second or third greeting | V5 |
| 13 | The King's last words when Kingsoul is picked up (a key that clashes with another line) | V5 |
| 14 | The Dreamers' plaque: six parts in a row. Only the first has a recording; the others are silent, as in the original | V5 |
| 15 | The fountain plaque in the City of Tears. The Black Egg prompt that the source also names has no recording | V5 |
| 16 | The Grimm reminder and the King's lines in the Abyss climb, spoken as they appear | V5 |
| 17 | Room sound: nine effects (none, dream, cave, spa, cliffs, room, arena, sewer pipe, fog canyon), chosen from a list of rooms, 0.1 s blend | V6 |
| 18 | Four sets of tablets with their own effect | V6 |
| 19 | Original character voices are silent while a recording exists: 40 sounds never start; other sound sources are muted during dialogue except a list of effects that must stay | V7 |
| 20 | Muted loops resume after the dialogue | V7 |
| 21 | Special cases: Iselda's shop greeting (quieter, not the first time), Mask Maker's voice loop, Lemm and Sly in their shops, relic talks, the Fluke Hermit | V7 |
| 22 | Five game texts changed to match what is spoken (`SHOP_DESC_NOTCH_4`, `HORNET_FOUNTAIN_1`, `WITCH_REWARD_2A`, `WATERWAYS_GREET`, `WATERWAYS_BOUGHT`) | V8 |
| 23 | Volume 0 to 10 for the voices only | V2 |

## Dream Nail and bosses

| # | What the original does | Req |
| --- | --- | --- |
| 24 | Speaks the thought when an enemy is hit with the Dream Nail, with the enemy's own voice group | V9 |
| 25 | Several voices per thought; each enemy keeps the one it got, saved with the save | V9 |
| 26 | Common enemies share three voice groups (GB1, GB2, GH) | V9 |
| 27 | The bug on the mace, one of four lines | V9 |
| 28 | Oro's other line, with the usual text on screen | V9 |
| 29 | The thought ends when its enemy dies | V9 |
| 30 | Setting: Dream Nail Dialogue, on by default; also covers the dream dialogue box | V9 |
| 31 | Boss shouts without the Dream Nail: False Knight, Failed Champion, Oro and Mato, Collector, Soul Tyrant, Grey Prince Zote, Dung Defender, Radiance, Absolute Radiance; at set moments, with the original waits and chances | V10 |
| 32 | Shouts at health marks: Soul Tyrant, Hornet twice, Oro | V10 |
| 33 | Up to three random lines at even health marks for 16 more bosses, eight of them only once the Dream Nail is owned. Broken in the original: it looks for names without the `$Boss$_` prefix, so nothing or a wrong line plays. The right recordings are in the file | V10 |
| 34 | Setting: Automatic Boss Shouts, off by default, offered when Dream Nail Dialogue is off; the shouts also play while Dream Nail Dialogue is on | V10 |

## Menus that speak

| # | What the original does | Req |
| --- | --- | --- |
| 35 | Inventory and equipment descriptions | V11 |
| 36 | Charm descriptions | V11 |
| 37 | Hunter's Journal: description, or the Hunter's note once unlocked, 0.3 s after selection; all menus wait 1 s after the shop or inventory has opened and 0.3 s after that | V11 |
| 38 | Shop item descriptions | V11 |
| 39 | Closing the shop or the inventory stops the voice | V11 |
| 40 | Settings: Shop (on) and Inventory (on) | V11 |

## Reading aids

| # | What the original does | Req |
| --- | --- | --- |
| 41 | Auto Scroll: next page when the recording ends, off by default | V12 |
| 42 | Speeds: Instant 0 s, Fast 0.25 s, Normal 0.6 s (default), Slow 1 s | V12 |
| 43 | Auto Scroll turns pages silently and stops at choices and at the end of a conversation | V12 |
| 44 | Scroll Lock: a page heard for the first time cannot be passed until its recording ends; off by default; remembered per save | V12 |
| 45 | The "next page" arrow is hidden when both are on | V12 |
| 46 | Dampen Audio: the game's sound drops by 45 % over 1 s while a voice plays; off by default; dream music and the Dream Nail sound stay; it also holds for as long as the shop or inventory is open, and through the middle of a two-part conversation (row 2) | V13 |
| 47 | Dampen Audio is refused while the game's volumes are below 9 or above the voice volume | V13 |

## Extras

| # | What the original does | Req |
| --- | --- | --- |
| 48 | The grub in Abyss_19 has nine new thoughts, told one by one, then "..." | V14 |
| 49 | Pale Lurker can be spared: after the fight it talks, takes the Delicate Flower with new animations, and stays in its room afterwards with new idle and dream lines | V15 |
| 50 | Eternal Ordeal: Zotes shout one of three lines, 40 % of the time. Broken in the original: `ZOTE_1` to `ZOTE_3` do not exist, while `EO_ZOTE_…` recordings made for it do | V14 |
| 51 | Holding 5 and 7 on the keyboard has Zote recite his 57 precepts | V14 |
| 52 | Achievements: Disdain, Kindness, Alubafar (hidden); Consideration, Ambition, Chronology, Acquisition, Compendium Vocalization (hear every line of each kind), with pictures and progress kept across saves | V16 |
| 53 | Main menu style "Reclaim Hallownest": a video with its own music, selected once by itself | V17 |
| 54 | Title picture; once the settings have been opened, an alternative one time in a thousand | V17 |
| 55 | Small mod icon beside the title | V17 |
| 56 | Own scrolling credits, scrollable. From Extras: without music, then back to the main menu. After endings C, D and E, in place of the game's credits: with their music, then a thank-you page where the player chooses the main menu or the game's own credits | V17 |
| 57 | "Please wait while audio is loading" with a percentage, when a game is started too early | V1 |
| 58 | A note on the save screen that recommends reviewing the audio settings, until they are opened once | V2 |
| 59 | Settings page, and a button to it from the game's audio options | V2 |
| 60 | Link to the mod's Discord | V2 |
| 61 | Developer page: choose an effect, type a name, play it | V18 |
| 62 | Extra recordings: a loose `audiobundle` file wins over the built-in one; other mods can add their own | V1 |

## Recordings behind the rows

Looked up in the recordings file named above (4,479 different names). A row that is not here follows the general rule of its section, and a line without a recording stays silent.

| Rows | Names | Found |
| --- | --- | --- |
| 5 to 8 | `JINN_OFFER_TALK_0`; `DREAM_JIJI_0` and `_1`; `<warrior>_INSPECT_0` and `_ALT_0` for all seven; `WHITE_DEFENDER_OUTRO_1A_0` and `_1B_0` | all |
| 9 | `GRUB_BOTTLE_DREAM_0_1` to `_45` | all 45 |
| 10, 12, 13 | `RANDOM_POEM_STUFF_0`; `ELDERBUG_INTRO_MAIN_0` to `_4` and `ELDERBUG_INTRO_MAIN_ALT_0` to `_4`; `KING_SOUL_PICKUP_KING_FINAL_WORDS_0` | all |
| 14 | `DREAMERS_INSPECT_RG1`, without a page number; `RG2` to `RG6` | the first only |
| 15 | `RUINS_FOUNTAIN`, without a page number; `PROMPT_MAP_BLACKEGG` | the first only |
| 16 | `GRIMM_REMINDER_1_0`; `KING_ABYSS_01_0` to `_05_0`, `KING_ABYSS_FINAL_A_0` to `_C_0` | all |
| 22 | first page of each of the five changed texts | all |
| 24, 26 | `$<enemy>$_<key>_0_<voice>`; 135 names have voices of their own, the groups included (GB1 136 recordings, GB2 48, GH 156) | |
| 27, 28 | `$MACE HEAD BUG$_FK_MACE_1_0_1` to `_4_0_1`; `$ORO$_ORO_2_0_1` and `$ORO$_ORO_ALT_2_0_1` | all |
| 31, 32 | every shout, as `$<boss without its number>$_<key>_0_1` | all 42 |
| 33 | `$<boss>$_<key>_…`: three each; six for Mage Knight, Grimm and Nightmare Grimm; eight for the Lobster and the Massive Moss Charger; ten for the Lancer | all 16 bosses |
| 35, 36, 38 | `INV_DESC_…` 56, `CHARM_DESC_…` 50, `SHOP_DESC_…` 40 | |
| 37 | `DESC_…` and `NOTE_…`, 340 together | |
| 48 | `GRUB_BOTTLE_DREAM_S_0`, then `GRUB_BOTTLE_DREAM_S_1_0` to `_8_0`; the final "..." has none | all nine |
| 49 | `LURKER_…`, 24 recordings | all |
| 51 | `ZOTE_EO_PATIENCE_0`, `PRECEPT_1_R_0`, `PRECEPT_2_0` to `PRECEPT_57_1` | all 57 precepts |
| 56 | `CREDITAUDIO`, the sound of the credits; it is in the recordings file, not with the credits' pictures | yes |

## Left out

| # | What | Why |
| --- | --- | --- |
| 63 | The game's main menu is removed unless the computer's system language is US English | A better answer is in place: Dual Souls leaves the menu alone. The voices are English in every game language, and V3 says what happens in the others |
| 64 | "Missing dependencies" title and errors when one of the two mods is absent | There is one feature, not two mods. V1 covers a missing or damaged file |

## Present in the source but not in the mod

These are switched off or cannot be reached in the original, so there is nothing to copy: Lemm's deposit box and its achievement (Impatient), the lever under Zote's statue with its achievement (Last Laugh) and Zote's reactions after a failed ordeal.

Pale Court (a separate boss mod with a separate voice pack) is supported by the original through a few extra keys. They are harmless without that mod, and Pale Court cannot be installed in Dual Souls. V4 includes the keys, V1 accepts its voice pack like any other extra recordings.
