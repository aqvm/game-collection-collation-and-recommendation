# Sprints

Sprints are ordered capability increments, not calendar boxes. Each ends in working software or a decision that unblocks working software. A sprint may be split into smaller implementation tasks without changing its outcome.

**Order agreed on 2026-12-12:** finish Sprint 4 with *what tags mean*, then interaction feel (5), missing DLC (6), insights and charts (7), installer and backup (8), Epic (9) and GOG (10). Notes written before that date use the old numbers, where 5 was insights, 6 Epic, 7 GOG and 8 the installer.

## Sprint 0 — Foundations and evidence

**Outcome:** A buildable Windows-first solution with enforceable architecture, CI, a code-defined desktop shell, and resolved first-order technical unknowns.

- [x] Initialize Git.
- [x] Choose Apache-2.0 or MIT, create a non-`main` implementation branch, and add contribution/security basics.
- [x] Pin current .NET LTS and dependencies; enable nullable types, analyzers, deterministic builds, formatting, and warnings policy.
- [x] Create Domain/Application/Infrastructure/Desktop/test project boundaries.
- [x] Render a small Uno C# Markup library shell from fake data; check keyboard/focus, virtualization approach, startup/package size, testability, and OS integration.
- [x] Confirm or replace Uno using ADR-003 exit criteria—no parallel production prototypes. (Later replaced by Avalonia in the Sprint 2 rewrite; see ADR-006.)
- [x] Establish SQLite migration/recovery test and OS credential-vault abstraction.
- [x] Add structured redacted logging, background job state model, and activity-panel skeleton.
- [x] Write Steam capability/authorization report with sanitized fixtures.
- [x] Create initial threat model and data inventory.

**Demo:** The app opens quickly, browses a large fake library smoothly, shows a detailed fake background job, and passes CI.

## Sprint 1 — Trustworthy local library

**Outcome:** A useful offline library from a real Steam account.

- [x] Implement the narrowest responsible Steam connection/import path established in Sprint 0.
- [x] Store immutable sync observations, platform copies, canonical games, and connection health.
- [x] Implement idempotent snapshot/diff/reconciliation with cancellation and recovery.
- [x] Browse, search, filter, and open a game detail view from cached local data.
- [x] Implement preferred-copy selection and explain why a copy is preferred.
- [x] Implement purgatory and the explicit recovery filter; test exclusion invariants.
- [x] Allow durable correction of editable metadata and lifecycle state.
- [x] Surface detailed synchronization phases, changes, errors, and retry state.

**Demo:** Disconnect the network, launch immediately, browse the previously imported real library, inspect copies, exclude/restore a game, and rerun sync without duplicates.

> Live-account demo status: pending user-provided SteamID64 and Web API key. Fixture-backed connector, reconciliation, exclusion, recovery, and offline-cache tests pass locally.

## Sprint 2 — Identity, manual ownership, and backlog

**Outcome:** The library remains correct when automation is incomplete and begins helping the user choose intentionally.

- [x] Implement versioned JSON import with schema, preview, validation, and transactional errors.
- [x] Implement UI-driven one-off manual game/copy entry.
- [x] Add confidence-based identity matching and merge/split review workflow.
- [x] Add edition/remaster/inferior/supersedes relationships.
- [x] Add explicit lifecycle states and conservative activity-derived suggestions.
- [x] Put every active game in a context-agnostic calculated backlog (ADR-007; explained score, `BacklogPolicy` v1).
- [x] Support removal, restoration, manual priority, and reordering without losing calculated rank.
- [x] Add basic cover-art cache and responsive placeholders.

**Demo:** Import mixed manual data, resolve an ambiguous identity, relate a remaster, and curate a backlog without corrupting platform facts.

**Reassessment (2026-09-08):** Implementation and regression coverage have progressed, but this sprint has not passed its desktop acceptance demo. See [the earlier assessment](research/sprint-2-reassessment.md).

**Rewrite (2026-12-11):** The app was rewritten on Avalonia, with a new domain model (lifecycle provenance, a derived and explained backlog, reversible identity decisions). The demo journeys (import with preview, merge and undo, relate a remaster, pin, reorder, remove and restore) now run as automated headless UI tests. A live Steam account demo remains for the person to run. See [the rewrite assessment](research/sprint-2-rewrite.md).

## Sprint 3 — Metadata that knows the games

**Outcome:** Games acquire useful recommendation traits passively, transparently, and without harming foreground performance.

- [x] Evaluate metadata providers for coverage, license, attribution, caching, limits, and cost. See [provider evaluation](research/sprint-3-metadata-providers.md): Steam store and player tags, Wikidata, and IGDB with the person's own credentials; no AI step.
- [x] Implement provider interfaces, evidence/provenance storage, and confidence aggregation.
- [x] Implement low-priority prioritized research queue with resource budgets, pause/cancel, checkpoint, retry, and provider backoff.
- [x] Populate the six initial recommendation dimensions and tags.
- [x] Always retain a provisional assessment; flag very low confidence.
- [x] Create game-level evidence and correction UI.
- [x] Ensure user overrides persist across re-research and retain audit history.
- [x] Add recommendation-readiness and low-confidence coverage reporting.

**Progress (2026-12-12):** The six scales and their evidence are modelled in the domain (`Traits.cs`), and `TraitPolicy` v1 turns evidence into explained values with confidence. The Steam and Wikidata sources are built behind `IMetadataSource` and checked against live data. Evidence, attempts and corrections are stored (schema 9). The research queue runs after launch, backlog first, one request at a time, checkpointed after each request, and backs off when a source is busy. Each game's detail pane now has a "How it plays" section: the six scales, each with how sure the app is (a guess is drawn hollow), its strongest reasons, and the sources with when they were checked and a link to each. Any scale can be corrected with a slider. A correction is drawn in the accent colour, can be undone, can be reset to the researched value, and survives later research. The library overview reports how many games are described, how many are still partly guessed, and how many you have corrected, and offers "Research now". IGDB is built and connects on the Connections page with the person's own Twitch credentials. It adds genres, themes and measured time to beat, which settles the Commitment scale. Disconnecting deletes everything it told the app. All three sources have now run across a real library, and nearly every game has evidence. That run also showed that two scales barely separate games: Neglect sits at or near its maximum for most games, with every never-played game from the first import at the same value, and Novelty clusters around the middle. Sprint 4's slider calibration addresses both.

**Demo:** Add an obscure game, continue using the app smoothly while research runs, inspect its sources/confidence, correct a trait, and re-run research without losing the override.

## Sprint 4 — One game tonight

**Outcome:** The app gives one responsive, defensible recommendation rather than another overwhelming list.

- [x] Define calibrated slider semantics and deterministic scoring formula.
- [x] Implement eligibility gates for purgatory, never-recommend, lifecycle constraints, and inferior editions.
- [x] Combine slider fit, backlog intent, neglect, confidence, and revealed preferences.
- [x] Show one recommendation with trait metrics, evidence confidence, score contribution, and natural-language explanation.
- [x] Recompute when sliders change without displaying an alternative queue.
- [x] Implement rejection/cooldown and metadata-correction-aware feedback.
- [x] Attribute subsequent play as positive signal conservatively.
- [x] Store algorithm version and complete recommendation event for debugging.
- [x] Validate with golden libraries and adversarial edge cases.

**Progress (2026-12-12):** `RecommendationPolicy` v1 chooses one game and explains every point (see [slider semantics and scoring](Recommendations%20and%20Research.md#slider-semantics-and-scoring-v1)). `TraitPolicy` v2 spreads Neglect over 15 years instead of two, and treats the age of a never-played game from a platform's first import as a guess. The policy has golden and edge-case tests and gives varied, sensible answers on a real library. The Tonight page shows the one game, a plain-language reason, what counted, and its six scales, which can be corrected in place. Sliders recompute the answer at once. "Not tonight", "I'll play this" and "Never suggest it" are stored with everything that produced the answer (schema 10), and each can be undone. "Never" can also be reversed in Settings. A rejection straight after a correction rests the game without counting against it later. A Steam sync credits an accepted pick only if playtime grew and the last session fell within three days. That credit is recorded and shown, but does not change scores yet. The sprint's demo runs as automated UI tests. It remains for the person to try the page on their own library.

**Demo:** Move an individual slider, see the single recommendation and explanation change for the stated reason, correct bad metadata, reject it, and receive a new eligible game.

### Follow-up: what tags mean

**Outcome:** The scales mean what the person means by them, and a wrong meaning is corrected once for every game instead of once per game.

Sprint 4 stays open until this is done, because a recommendation is not defensible when its reasons are wrong. It comes before Sprint 5: a big reveal makes a badly reasoned pick worse.

**What is wrong.** The person was offered Hero Siege as a "thinking" game because it is tagged Bullet Hell. Checked against their library on 2026-12-12 (437 researched games):

| Finding | Consequence |
|---|---|
| Bullet Hell, Souls-like, Difficult, Precision Platformer and Competitive all pull toward thinking. The table confuses *demanding* with *thoughtful*, and Intensity already measures demanding. | 162 games carry at least one of these tags. 72 of them lean toward thinking only because of them. |
| Hero Siege's main tags (Action RPG, Hack and Slash, Action Roguelike) say nothing about thinking. | Two minor tags decided the scale alone. Gaps matter as much as wrong values. |
| Likewise Relaxing and Cozy pull toward vibing, and Intensity already measures relaxing. | Vibing may be partly a copy of relaxing, so an intense game one can play on autopilot has nowhere to go. |
| The library has 968 different tags, but 73 have any meaning, and the 30 most influential carry 88% of the effect. | Reviewing a few dozen tags fixes nearly everything. Reviewing all of them would be wasted effort. |

**First, better defaults (`TraitPolicy` v3):**

- [x] Agree with the person what thinking and vibing mean: *thinking* is stopping to plan, work out or decide; *vibing* is letting hands and instinct play. How hard or how calm a game is belongs to Intensity alone.
- [x] Go through every table against that. Bullet Hell moves to vibing, and Difficult says nothing about thinking.
- [x] Give meanings to common tags that have none, such as Action RPG, Action Roguelike, Turn-Based Combat and Tower Defense.
- [x] The person reviews the most influential tags in one sitting, before the tables are changed.
- [x] Turn the agreed examples into calibration tests, Hero Siege first. Report which games move, before and after.

**Progress (2026-12-12):** The better defaults are done. The person reviewed suggested meanings for 58 tags and changed four: Casual and Relaxing lean further toward vibing than suggested, and Turn-Based and Resource Management are strongly thinking. On their library, 102 games changed sides between thinking and vibing: Hero Siege, Nuclear Throne and Dead Cells became vibing, and Disco Elysium became thinking. Thinking values that were only guesses fell from 60 to 3, and commitment guesses from 102 to 57. Dark Souls III counted as thinking in an earlier calibration test only because it is hard, so that test was changed on purpose.

**Then, the person's own meanings, in the app:**

- [x] A "What tags mean" page listing tags by how much they affect this library. Each shows a few owned games that carry it and where it leans on each scale: one end, the other, or "says nothing".
- [x] Correct it where it is noticed: a reason such as "Tagged Bullet Hell" opens that tag's meaning.
- [x] Before saving, say how many games would move and name a few.
- [x] Keep personal meanings apart from the defaults. They survive updates, can be undone and reset, and the explanation says when one was used.
- [x] The order is fixed: a correction to one game beats a personal tag meaning, which beats the default.
- [x] List common tags that still say nothing, so gaps are visible.
- [x] When several single-game corrections disagree with the same tag, suggest changing the tag. Never change it unasked.

**Progress (2026-12-12):** The Tags page is built (Ctrl+6; Settings moved to Ctrl+7). Tag reasons in the detail pane and on Tonight open the tag, with a way straight back. Each scale offers five choices, and choosing what the app already thinks is not stored as a personal meaning. Personal meanings are stored separately (schema 11), and an upgrade backs the library up first. A suggestion needs three corrections that contradict the tag and more than twice as many as agree with it. The demo below runs as an automated UI test. On a copy of a real library (438 games, 968 tags), the preview matched what saving did, and undo restored every value. It remains for the person to try the page on their own library.

**Not chosen:** correcting games one by one (hundreds of edits for one mistake), or learning meanings automatically or with AI (the reasons could no longer be trusted or explained).

**Demo:** Open the reason "Tagged Bullet Hell", say it means vibing, see which games move, and watch the explanation change on all of them. Undo it, and they all return.

## Sprint 5 — Interaction feel ("juice")

**Outcome:** The app is fun simply to touch. Everything a person does gets an immediate, physical answer, and the moments that matter feel like they matter.

Today motion is a 3-pixel lift on cover hover and a few short fades. Panes and dialogs appear at once, a dragged backlog row does not move, and finishing a game looks the same as editing a note.

- [x] Define the feel: a small set of shared springs (`Feel`) and scripted moments (`Timeline`), so every surface moves alike.
- [x] **First slice, tried by the person before going further:** covers that tilt and catch light under the pointer, backlog rows that lift and make room while dragged, and a real moment when a game is marked done.
- [x] Presses, toggles, chips and sliders that respond the instant they are touched.
- [x] Continuity: a cover travels into the detail pane, and panes, dialogs and notifications arrive from somewhere.
- [x] The Tonight reveal, described below: set the mood, commit, then one game arrives with anticipation. Turning it down visibly sends it away.
- [x] Something to do just for fun: shuffling the library.
- [x] **Scales that read at a glance.** In "How it plays", the scale's name sits on the left of the line above the bar with "Sure" and "Correct" on the right, so the scale seems to run from Novelty to Correct. The real ends, Familiar and Novel, are below in fainter text. The two ends must be what the eye pairs with the bar, and the certainty and the correction must not look like an end. This applies everywhere scales appear: the detail pane, Tonight and its mood sliders. (From the person's testing on 2026-12-12.)
- [x] Optional sound with volume and mute. Enabled by default during the current testing pass.
- [ ] Reduced motion gives every moment a still equivalent. Keyboard, focus and screen-reader behaviour is unchanged.
- [ ] Measure frame time while dragging and scrolling a real library. Motion never delays input.

**Progress (2026-12-12):** The first slice is built, and the person tried it and approved it. Three shared springs (`Feel`) drive it. Covers lean toward the pointer and catch light. A dragged backlog row lifts, the others make room, and it glides into place. Marking a game done brings a medal and confetti, and only when it was not already done. With reduced motion, covers stay still, rows move without gliding, and the medal appears without confetti. Scales now have their two ends in bold directly above the bar, with the end a game leans toward brighter; the name, certainty and correction sit together on the left. The older fades do not use the shared springs yet, and frame time has not been measured.

**The Tonight reveal.** Before this, the pick changed live as the sliders moved. That invited nudging them until a game sounds good, which is browsing with extra steps and defeated the point of being given one answer. From the person's testing on 2026-12-12:

- [x] Opening Tonight shows only the mood sliders. No game, cover or score is on the page, and nothing about the answer leaks while a slider moves.
- [x] One button commits. It works with no slider touched, which means "surprise me".
- [x] The reveal is the biggest moment in the app: a short build-up, then the game, then why. A key press or click skips the build-up.
- [x] Going back to the sliders is always possible. It puts the game away again, and a new answer needs a new commitment.
- [x] "Not tonight" earns another reveal with the same mood. The next game is never shown in advance.
- [x] Correcting a scale or a tag after the reveal updates the explanation but never swaps the game underneath the person. The page offers to pick again instead.

This replaces Sprint 4's "recompute when sliders change". The scoring does not change, only when it is shown.

**Progress (2026-12-12):** The reveal is built, and the person tried it and approved it. Committing deals a face-down card, light in the cover's colour gathers around it, and it turns over into the game. The build-up takes 1.7 seconds the first time and 1.1 seconds after a refusal. With reduced motion the card lies still for 0.8 seconds. Choices made along the way:

- A revealed game stays when the person visits another page, so following a tag and coming back does not lose it. It is put away after 16 hours.
- Undoing "Not tonight" brings that game back, unless the person has gone back to the sliders since.
- "Pick again" appears whenever another game would now win, whatever changed. It never names that game, and the current one is not recorded as turned down.

**The same feel everywhere.** After the reveal, the person asked for that quality in every interaction, down to an ordinary click on a game.

**Progress (2026-12-13):** The person tried and approved these interactions and would like even more playful feedback.

- Every button, chip, list row and drop-down dips toward where it is pressed and springs back. What counts sends out a ring and sparks, sized to how much it matters. Only the drawing moves, so a press at the very edge still counts.
- A slider's thumb swells in the hand, ticks at every tenth and sparks at the ends.
- A clicked cover flies into the detail pane. Going through games quickly with the arrow keys skips the arrival, so the pane never blinks.
- Pages arrive from the side of the sidebar they lie on, and a light in the sidebar runs to the current one. Dialogs, notifications and counts move too.
- The Shuffle button deals the library in a new order. Sorting and filtering move the cards instead of replacing them.
- Testing this showed that the arrow keys, Home and End never reached the library grid. They do now.

Frame time was measured in a test window with 440 invented games, on the development computer with software drawing. The median frame took 8 ms while shuffling and 14 ms while scrolling, and 1 in 20 scrolling frames took about 25 ms or more. Opening a game takes one longer frame, up to 76 ms the first time. Still open: the same measurement in the real window and while dragging, a check with a screen reader, and sound.

### Sprint 5.5 — Excessive and Unnecessary Delight

The four Juice settings range from Reduced to Standard, Unrestrained and Deranged. The current test defaults are Deranged and sound on at 28%. Saved choices take precedence. Reduced motion overrides the Juice setting. Ctrl+7 opens Settings.

- The library responds to nearby pointers, scrolling, clicks and selection. Newly discovered covers turn over and the selected game's color lights the page. Shuffle gathers the visible cards, riffles them and deals them out again. Repeat for a bigger show.
- Pinning, removing, merging, undoing a merge, correcting a scale and finishing a game each have distinct feedback. Completed games retain a stamp on the cover. The medal spins when clicked.
- Tonight's sky takes its color and movement from the mood sliders. Refusing sends the card tumbling away. Accepting brings the chosen cover forward and stamps it for tonight.
- Windows plays locally synthesized 48 kHz stereo effects. The low slider stop descends and the high stop chimes upward. The mixer prepares the sounds once, then queues short blocks as Windows returns them.
- Each extra Shuffle press kicks the deck apart immediately. Scroll speed controls pitch and full turns around a horizontal axis. Pins follow their games during reordering. Hover sparks are reserved for interactive targets. Clicks make ripples even on empty space.
- On Tonight, low Intensity weaves an aurora and high Intensity brings fireworks. Thinking adds facets and Vibing leaves delayed color trails. Novelty sets the palette, Session controls the rhythm, Commitment sets the size and complexity, and Neglect ages the starfield toward amber.

**Progress (2026-12-13):** Saving what a tag means now has its own moment, because one choice rewrites the explanation on every game that carries the tag. The page dims and a ripple leaves the Save button. Each game that moved appears where it sat on its scale and rides to where it sits now, overshooting a little. A game that changes sides snaps as it crosses the middle, and each landing ticks a step higher. A count climbs to the true total, then a suspended chord resolves under "“Strategy” now means what you say". Going back to the app's meaning plays the same moment with its own words. It never takes a click, any press or key hurries it to the end, and leaving the page ends it. With reduced motion the finished picture shows, still, for about two seconds. Shown games are capped at 12 (18 when Deranged), on up to three scales; the count always covers every game that moved. The person tried it on their own library and approved it.

**Progress (2026-12-13):** "No" and "take that back" now have bodies too.

- A form that turns down what was typed shakes its head with a low "uh-uh", every time, not only the first. This covers the Steam key, the IGDB credentials and adding a game by hand.
- A failure notification shakes the bell and turns its badge red until the list is opened. The badge stays red with motion reduced. The failed notification shakes once the first time the list shows it.
- Undo winds time back: rings close in on the middle of the window over a falling whirr and a clunk. Asking to undo with nothing left makes the "Ctrl+Z undoes the last change" hint shake and blush.
- Unpinning pulls the pin out with a pop and lets it fall away. Restoring to the backlog lifts the card and sails it back up into the deck, the opposite way to removal. Undoing a removal plays the restore.
- Shakes sit on top of whatever transform a control already has and give it back afterwards.

Not yet tried by the person.

**Progress (2026-12-14):** Hover and typing answer too.

- List rows lean a few pixels toward the pointer and spring back when it leaves. They are too wide to grow, so they lean instead. This covers tag rows, backlog rows and duplicate decisions.
- Every text box takes a faint push and a soft key sound with each key. Erasing pulls it in with a lower sound, and clearing it all at once makes a paper whisk. A search box's magnifier wiggles as you type. Deranged also throws a glint from the caret.
- When the library search, the backlog filter or the tag search goes from finding something to finding nothing, the box gives a gentle head-shake with a hollow knock. When it finds something again, it pops.
- Holding Space on a focused button presses it down, as a held mouse button does, and letting go clicks.
- With motion reduced the sounds remain and nothing moves.

Not yet tried by the person.

**Progress (2026-12-14):** Finishing is no longer the only moment. Each one has its own badge, motion and sound.

- Starting a game launches streaks upward from a green play badge ("Let's play!"). Pausing sends motes out that stop dead and breathe. Setting a game aside lets ash fall and sway under "Set aside, with thanks", as a kind goodbye rather than a failure. Endless sends sparks round a figure eight. Unplayed, Playtest and Unsorted pass quietly. Choosing a state a game is already in plays nothing.
- A sync you start that brings new games streams colour into a library badge while the count climbs, with a tick at every tenth: "2 new games", or "438 games arrived from Steam" the first time. A sync with nothing new says so in its notification and stays quiet. Syncs the app runs in the background never play a moment.
- Connecting Steam or IGDB, adding a game by hand and importing games each mark the moment.
- Deciding the last possible duplicate shows "All clear: no duplicates left", after any merge moment has finished.
- With motion reduced the badge and words appear still, and an arrival shows its full count at once.

Not yet tried by the person.

**Progress (2026-12-14):** Status buttons no longer hitch. The person noticed a stall on every press; on their own library (454 games) each press held the interface for about 215 ms before the moment, plus about 170 ms of waiting for the save.

- Every page refreshed every cover by checking the disk and writing its last-used time, 454 file writes per press. The cover cache now remembers what it found and marks a cover as used once a session.
- The status chips were thrown away and built again with each change, so the one under the pointer vanished mid-press. They are kept now and light at once, before the save.
- The card grid was handed a new list after every change, so it let go of every card on screen and took each back. The same cards in the same order keep the same list.
- The six "How it plays" scales and their reasons were rebuilt each time (25 to 60 ms). They are kept and given the new facts.
- Tonight weighs the library again after the frame that shows the change, not inside it.
- The moment plays on the press, not after the save. A save that fails still says so.
- Measured in Debug on a copy of the library: the pages' refresh work after a press fell from about 215 ms to about 15 ms, and the detail pane's rebuild from about 50 ms to about 4 ms. Not yet measured in the real window.

The last timed fades are on springs: a cover fading in, a card's lifted shadow, the selection ring, the backlog row's buttons and the light behind the library. A card the pointer crosses quickly turns back halfway up. The light drifts from one game's colour to the next. The old timed-transition helpers are gone, so nothing in the app moves on a fixed clock any more. With motion reduced these arrive at once.

Not yet tried by the person.

**Demo:** Someone who does not care about backlogs picks up the mouse and plays with the app for a minute. With reduced motion on, nothing is lost but the movement.

**Depends on:** nothing. The Tonight reveal needs Sprint 4.

### Closing Sprint 5

Assessed on 2026-12-18. The solution builds with no warnings and all 276 tests passed in Debug. No new delight is planned; these are what stands between here and Sprint 6, in order.

- [x] Make `dotnet format --verify-no-changes` pass, which CI runs.
- [x] Say to a screen reader what is only shown: notifications, the words of each moment and of the tag moment, a form's refusal and "nothing left to undo". Checked on Windows with a UI Automation listener: one announcement per message. A listener hears nothing until something has read the window's contents, so the Narrator walk below must confirm that Narrator does.
- [ ] The person tries what is marked "Not yet tried": refusal and undo, hover and typing, the other moments, the status-button speed-up and the last springs.
- [ ] Measure frame time in the real window on the real library, in Release: scrolling, shuffling, dragging a backlog row, a status press, at Standard and Deranged.
- [ ] Walk the demo twice, with Narrator and keyboard only, and with motion reduced.
- [ ] Commit, merge the tag-meanings pull request (#4), then open and merge one for this sprint.

Left for Sprint 8, on purpose: which Juice level and sound setting a new person starts with. Today it is Deranged with sound on, chosen for testing.

### Entering Sprint 6

The sprint starts with its feasibility gate and builds nothing until DLC ownership is settled:

1. Try `IStoreBrowseService/GetDLCForApps` with the person's own key, on a few games whose DLC they know they own and do not own. The app reads the key from Credential Manager; it is never printed, logged or saved in a fixture.
2. If it returns ownership, record the response as a sanitized fixture and write down the terms.
3. If it does not, compare reading Steam's local files with ticking by hand, and the person decides whether the sprint is still worth it.

## Sprint 6 — The full experience: missing DLC

**Outcome:** Before starting a game, the person can see whether it has gameplay-meaningful DLC they do not own, and about what completing it would cost at full price.

**Feasibility gate, first.** What was checked on 2026-12-12:

| Need | Finding |
|---|---|
| Which DLC a game has | Available. The store's `appdetails` lists DLC app IDs without a key. |
| Base price of each DLC | Available. `IStoreBrowseService/GetItems`, which the app already uses for tags, returns price, description, release date and review count for up to 50 items a call. |
| Whether DLC is gameplay or cosmetic | No source says so directly. Steam gives the parent game's tags to its DLC, so tags do not help. Names and descriptions do ("expansion", "story pack" against "portrait", "soundtrack"). IGDB separates expansions from other DLC. |
| **Which DLC the person owns** | **Unproven, and the sprint depends on it.** Steam's owned-games list leaves DLC out. `IStoreBrowseService/GetDLCForApps` is described by others as returning owned DLC, but refuses anonymous calls and has not been tried with a person's key. The fallbacks are reading Steam's local files, or the person ticking what they own. Never a Steam password or browser cookie. |

**Progress (2026-12-18):** The gate is settled: Steam will not say. `GetDLCForApps` refused the person's Web API key (401) for five games while the same key read their owned games (200), and a [community dump of Steam's definitions](https://github.com/SteamDatabase/Protobufs/blob/master/webui/service_storebrowse.proto) names no ownership field anyway. Local files are partial: of 464 owned Steam games 104 are installed, and 8 of those list DLC files, 14 DLC in all. The person chose to tick by hand, with those files pre-ticking what they prove.

**First slice (2026-12-18), not yet tried by the person:** a DLC section in the detail pane. **Check for DLC** asks Steam's store; each item shows its full US price, a judgement of gameplay, unsure or cosmetic with the reason, and a tick for owning it. Ticks and corrections are stored apart from the store's facts (schema 12) and can be undone. Passes, unreleased, free and unsold items are never added to the total. The judgement only trusts plain words. On real data that leaves all 12 Sims 3 expansions and several large Stellaris ones "unsure", so they are not counted until marked. IGDB, which separates expansions, is the next thing to try for them. The person has since tried this slice and said it works.

**Rest of the sprint (2026-12-18), not yet tried by the person:** a badge on covers and a **Missing DLC** filter; a line on Tonight that does not change which game is picked; a background round after research, backlog first, two seconds between games, a month before asking again, five minutes' wait when the store says it is busy, and a stop button (schema 13); and IGDB marking expansions when it is connected. The IGDB query is tested against recorded shapes only, not the live service. A game checked before IGDB was connected gains its marks at the next check. Passes and bundles stay left out of the total rather than being unpicked into what they contain.

- [x] Settle DLC ownership and record the terms. If nothing automatic works, decide whether ticking by hand is worth shipping.
- [x] Model DLC as belonging to a game, never as a library game of its own. Keep the observed price with its currency, country and date.
- [x] `DlcPolicy`: gameplay, cosmetic or unsure, with the reason shown. The person's correction wins and survives later checks.
- [x] Avoid counting twice: season passes and bundles that contain other DLC, free DLC, unreleased DLC, and DLC no longer sold.
- [x] Flag games with missing gameplay DLC on their cover, with a library filter.
- [x] In the detail pane: what is owned, what is missing, each base price, and the total, labelled as an estimate with its date.
- [x] On Tonight: say when the pick has missing gameplay DLC. Never hide a game for it unless the person asks.
- [x] Refresh through the research queue, backlog first, with the same politeness rules.

**Demo:** Open a strategy game with many expansions, see which gameplay DLC is missing and what it costs at full price, correct one misjudged item, and watch the flag and total update.

**Later, not in this sprint:** checking sales and suggesting when to complete a game. Platforms other than Steam.

**Depends on:** the research queue (Sprint 3).

## Sprint 7 — Delight and self-discovery

**Outcome:** Opening the application regularly reveals something accurate, surprising, and motivating.

**First slice (2026-12-18), not yet tried by the person:** a Home page the app opens on, with one insight, the games behind it, a way to ask for another, and the way to Tonight without naming its pick. Seven kinds of insight, each with what it counted: never played, playtime held by the top five, a long favourite left for a year, nearly all achievements, a tag whose hours outrun its count, games dropped within an hour, and games finished. Playtime claims count only games on a platform that reports it; purgatory is left out. What was shown is saved (schema 14), so kinds take turns across launches.

**Charts (2026-12-18), not yet tried by the person:** a Charts page (Ctrl+8) with a genre radar by count and by hours, games by status, how well each of the six scales is known, and games by platform. Each says what it counts, has a table of the same figures, and follows one platform filter. A game on several platforms counts under each and the page says so. Genres are a fixed list read from research tags.

**Accessibility checks (2026-12-19):** tests on every page check that controls have a name to be read out, that Tab reaches them, that keyboard focus changes what is drawn, that reduced motion holds the page still, that text colours reach 4.5 to 1 on every surface, and that sound off or volume zero plays nothing. They found two faults, now fixed: a backlog row's buttons could not be reached or seen from the keyboard, and the faintest text was too faint on raised surfaces. **Still to be tried by a person:** a walk through with Narrator.

**Measurements (2026-12-19), Release build on the development PC:**

| What | Result |
|------|--------|
| Start to Home, real window, 2,000 games added by hand, no covers | 2.0 to 2.2 s, about 315 MB working set |
| Laying out a page, 2,028 games, headless | 31 to 106 ms |
| Scrolling the whole library grid, layout only, headless | median 2 ms a step, 95th 28 ms, worst 64 ms |
| First sync of 2,028 games from a synthetic Steam | 3 s |
| Cover cache on disk, 2,028 small synthetic covers | 38 MB (real covers are larger) |
| Memory growth after scrolling past every cover | about 110 MB; at most 400 decoded covers are kept |

Smoothness on a real screen has not been measured: headless drawing is done in software, so it says nothing about it. To repeat the headless figures, set `GAMELIBRARY_MEASURE` to a number of games and run `MeasurementTests` alone.

- [x] Implement versioned, evidence-backed insight templates and freshness/diversity rules.
- [x] Build the home surface around one fresh insight and an invitation to Tonight. It must not show the pick, which is only ever revealed after committing to a mood (Sprint 5).
- [x] Add genre radar by playtime and by count.
- [x] Add backlog, recommendation-dimension coverage, and ownership-by-platform visualizations.
- [x] Add accessible tables, filters, definitions, confidence, and duplicate policies for charts.
- [x] Add reduced-motion, mute/volume, keyboard, focus, contrast, and screen-reader acceptance checks.
- [x] Measure scrolling, memory, artwork cache, and time-to-interactive.

**Demo:** Repeated launches rotate non-repetitive, sourced insights; charts agree with filtered library facts; all delight features respect accessibility controls.

## Sprint 8 — Installer and backup

**Outcome:** A non-developer can install, connect, understand, diagnose, and safely remove the Windows application.

**Decided (2026-12-20):** the installer is unsigned for now; crash reports stay on the computer; updates are checked only when asked; new people start on Standard with sound on.

**Progress (2026-12-20), not yet tried by the person:** an empty library opens on a welcome naming the launchers found. Settings has backup, restore (applied at the next launch, after keeping the current library), delete everything, a previewable diagnostic report, opt-in [crash reports](Crash%20Reports.md) and a version check. A [Velopack installer](Releases.md) builds locally and a tag builds it as a draft release. The packaged app starts in a sandbox; **it has not been installed or uninstalled**, and the release workflow has not run.

- [x] Build guided first-run launcher discovery and explicit connection selection.
- [ ] Package/sign Windows installer and clean uninstall behavior. (Packaged; unsigned; install and uninstall untried.)
- [x] Add update policy and release-channel design.
- [x] Implement previewable diagnostic bundle with redaction tests.
- [x] Implement explicitly opt-in crash reporting with a published data contract.
- [x] Add backup/export and disaster-recovery workflow; cloud backup remains deferred.
- [ ] Run security, accessibility, performance, migration, and fresh-machine release checks. (Automated checks pass; the [checks by a person](Releases.md#release-checks) remain.)
- [x] Publish privacy, security, contribution, support, and vulnerability-reporting documentation.

**Demo:** A fresh Windows user installs, imports, understands active background work, exports diagnostics, restores a backup, and uninstalls cleanly.

## Sprint 9 — Epic connection

**Outcome:** Add Epic ownership responsibly if the feasibility gate permits it; otherwise ship the best honest fallback.

**Progress (2026-12-20), not yet tried by the person:** the [investigation](research/sprint-9-epic-gog-feasibility.md) found no official way to connect either account, so one opt-in, read-only, previewed import on Connections covers Sprints 9 and 10. It adds Epic and GOG games that the library does not have yet, from the launchers' own files.

- [x] **First, one short investigation of both Epic and GOG:** feasibility, terms, threat model and capability matrix. Its result decides whether each sprint goes ahead, and which comes first.
- [x] Choose the Epic fixture strategy. (Invented games in the shapes seen on a real computer.)
- [x] Implement supported connection/local import/manual fallback according to the decision.
- [ ] Reconcile Epic copies with existing identities and preferred-copy policy. (The existing Duplicates suggestions apply; not tried on a real library.)
- [ ] Add Epic-specific ownership nature, playtime/achievement limitations, health, and errors. (Unreadable files are reported and each list shows its date. Every game arrives as owned; playtime only from Galaxy; no achievements.)
- [ ] Detect and display wishlist flags only where responsibly available. (None found.)
- [ ] Exercise duplicates, purgatory, backlog, statistics, and recommendations across platforms.

**Demo:** A Steam/Epic duplicate becomes one related library identity with two copies and a deterministic preferred copy—or the UI clearly explains the supported Epic fallback and missing capabilities.

## Sprint 10 — GOG connection

**Outcome:** Add GOG under the same evidence and degradation standards.

**Progress (2026-12-20):** delivered with Sprint 9's import, from GOG Galaxy's database.

- [x] Confirm the GOG findings from Sprint 9's investigation and choose the fixture strategy.
- [x] Implement the supported connection/local import/manual fallback.
- [ ] Reconcile GOG copies and product-separated editions.
- [ ] Add GOG-specific limitations and connection health. (Unreadable database reported; reading while Galaxy runs is untried.)
- [ ] Validate three-platform statistics, duplicate policy, and wishlist flags.

**Demo:** A three-platform library remains responsive, explainable, and correct across refresh, disconnect, exclusion, and identity correction.

## Later increments

- [ ] Sale watching for missing DLC, with suggestions for when to complete a game.
- [ ] macOS build, vault, packaging, launcher discovery, accessibility, and release validation.
- [ ] Linux build, Wayland/X11 validation, vault, packaging, and launcher discovery.
- [ ] Amazon Games feasibility and connector/fallback.
- [ ] itch.io feasibility and connector/fallback.
- [ ] Xbox/Microsoft, PlayStation, Nintendo, physical/emulated collection investigations.
- [ ] Optional client-side-encrypted cloud backup such as Google Drive.
- [ ] Deeper achievement/history insights and preference learning after sufficient local feedback.

## Release gates

Do not call a platform/connector supported until its happy path, offline behavior, failure recovery, disconnect, migration, diagnostics, and privacy behavior are tested. Do not promote a sprint merely because its checklist is long; promote it when its outcome is demonstrable.
