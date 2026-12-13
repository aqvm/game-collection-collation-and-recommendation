# Recommendations and Research

## Recommendation promise

The primary surface answers “What should I play tonight?” with exactly one game. The person sets a mood with the sliders and commits to it; only then is the game revealed. The explanation shows why the winner fits, what evidence supports its traits, and how revealed preferences affected it.

**One commitment, one answer:** nothing about the answer is shown while sliders move, so they cannot be nudged until a game sounds good. Once revealed, only the person replaces the game. A correction or background research updates its reasons, and the page offers to pick again if another game would now win.

**Personal tag meanings:** the default tables say what each tag means on the Thinking, Session, Intensity and Commitment scales. On the Tags page a person can change any of them to one of five steps (strongly or leaning either way, or nothing), for every game at once. A correction to one game beats a personal meaning, which beats the default. Reasons that rest on a personal meaning say so and are always among those shown.

## Initial sliders

- Familiar ↔ novel
- Thinking ↔ vibing
- Short session ↔ long session
- Relaxing ↔ intense
- Short completion ↔ long commitment
- Recently acquired ↔ long neglected

*Thinking* is stopping to plan, work out or decide. *Vibing* is letting hands and instinct play. How hard or how calm a game is belongs to relaxing ↔ intense, so a tag such as Difficult says nothing about thinking.

Each trait has a normalized value, confidence, provenance, and optional user override. Slider semantics and endpoints require user-facing definitions and calibration examples.

## Baseline scoring

Start deterministic and explainable. A candidate score combines:

- Distance from current slider targets, weighted by confidence.
- Backlog priority and explicit user ordering.
- Recency/neglect and acquisition context.
- Learned affinity from past choices without overwhelming explicit tonight settings.
- Diversity/cooldown so repeated rejection does not cycle immediately.
- Eligibility gates: purgatory, explicit “never recommend,” incompatible state, and inferior/superseded edition.

Persist the complete score breakdown and algorithm version for every recommendation. Do not begin with an opaque ML ranker. Personalization can later adjust documented weights and priors.

## Slider semantics and scoring (v1)

- **A slider that has not been moved counts for nothing.** It means "no preference", not "in the middle".
- **Sliders are relative to the person's own library.** Each end means "the most like this of the games you own" (`TraitStandings`). Raw trait values bunch together, so aiming at them would hardly change the answer. Guesses are left out of the comparison.
- **Fit:** up to 40 points per slider. A game that matches as well as a typical game gets none, a better match gains, and a worse one loses. Points shrink with uncertainty, so an unknown game counts as typical.
- **Backlog:** up to 20 points by rank, plus 15 if pinned. One clear slider outweighs both.
- **Taste:** up to 8 points for resembling what the person plays most, only when the familiar/novel slider has not been moved.
- **Rejection:** the game is set aside for 16 hours. After that it loses up to 40 points, fading to none 14 days after the rejection. If the person corrected the game within the hour before turning it down, only the 16-hour rest applies.
- **Set aside entirely:** purgatory, never recommend, removed from the backlog, done, abandoned, playtest, superseded, or no copy still available.

## Feedback semantics

- **Play after recommendation:** positive outcome, subject to a reasonable attribution window.
- **Reject without editing metadata:** negative tonight-context signal; surface another game.
- **Correct metadata then reject:** primarily a data-quality correction; do not overlearn dislike.
- **Never recommend:** hard eligibility exclusion, reversible in settings.
- **Inferior to another game:** relationship-based eligibility exclusion.
- **Manual backlog edits:** durable explicit preference stronger than inferred ordering.

The UI never queues several visible alternatives. Recommendation history can remain inspectable elsewhere for transparency.

## Backlog priority

Every active-library game begins in the backlog. A context-agnostic score orders it using intent, neglect, completion commitment, revealed preference, confidence, and user adjustments. Users can remove, restore, reorder, or explicitly prioritize games. Preserve both calculated score and user override so recomputation never erases intent.

## Metadata research pipeline

1. Create a low-priority job for a new or changed canonical game.
2. Resolve authoritative identity and store-page metadata first.
3. Collect permitted evidence from configured providers.
4. Extract candidate tags and trait assessments.
5. Aggregate values with source reliability and confidence.
6. Always produce a provisional assessment; visibly flag very low confidence.
7. Persist citations, retrieval time, raw-source reference/cache policy, and inference version.
8. Recalculate only affected recommendation and visualization features.

Research prioritizes games currently viewed, likely recommendation candidates, new acquisitions, and missing metadata. It runs with strict concurrency/CPU/network budgets and pauses under user activity or power/resource constraints where practical.

## Provider strategy

- The core experience must work without a paid key.
- Prefer authoritative store/product pages and licensed/open structured databases.
- Optional user-supplied API or AI keys may enrich obscure games.
- Never send credentials or the full personal library to an AI provider.
- Provider licenses, attribution, caching, robots directives, and redistribution terms must be recorded before integration.
- Forums and reviews are supporting evidence, not unquestioned facts.

## User overrides

Users may change subjective traits, tags, relationships, lifecycle state, and interpretation metadata. They may not rewrite observed playtime or achievements; corrections there are annotations or connector reconciliation. Overrides retain prior value, source, time, and optional reason.

## Evaluation

Maintain anonymized/synthetic test libraries and golden scoring scenarios. Test eligibility, boundary values, explanation/score agreement, correction semantics, deterministic ties, low-confidence behavior, and migration compatibility. Recommendation quality is evaluated separately from metadata coverage.

