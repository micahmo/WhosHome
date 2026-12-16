<script lang="ts">
  import type { NotificationPreference, PresenceView } from './types'
  import {
    deservesTimestamp,
    formatAge,
    formatDistance,
    formatDwell,
    formatShortDuration,
    formatTimestamp,
    formatTravel,
    stateLabel,
  } from './format'

  let {
    people,
    preferences = [],
    onTogglePerson,
  }: {
    people: PresenceView[]
    /** Empty when notifications are off for this browser, which hides the bells entirely. */
    preferences?: NotificationPreference[]
    onTogglePerson?: (preference: NotificationPreference) => void
  } = $props()

  function togetherTitle(names: string[]): string {
    const list = names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`
    return `Together with ${list}`
  }

  function preferenceFor(personId: number): NotificationPreference | undefined {
    return preferences.find((preference) => preference.personId === personId)
  }
</script>

<ul class="board">
  {#each people as person (person.personId)}
    {@const preference = preferenceFor(person.personId)}
    {@const moving = person.isMoving && !person.isStale}
    <!-- Includes stale people. Where they settled, and when, stays true whatever happened after we
         stopped hearing from them; only the running duration would be a claim we cannot support. -->
    {@const settled = person.stationarySinceUtc !== null && !moving}
    <!-- Driving distance when routing answered, straight line otherwise. Nobody describes how far
         away they are as the crow flies, and the fallback keeps a number on the card either way. -->
    {@const shownDistance = person.travelMeters ?? person.distanceMeters}
    {@const dwell =
      formatDwell(person.stationarySeconds) +
      (deservesTimestamp(person.stationarySeconds)
        ? ` (since ${formatTimestamp(person.stationarySinceUtc)})`
        : '')}
    <!-- The arrival time alone once a phone goes quiet. "Stopped for four hours" asserts they are
         still there; "arrived at noon" only asserts when they got there, which we do know. -->
    {@const arrived = formatTimestamp(person.stationarySinceUtc)}
    <!-- Time since they crossed the home radius: how long they have been home, or how long they
         have been out. Separate from dwell, which only measures the current stop and so says
         nothing about when someone moving around all afternoon actually left. -->
    {@const crossed = person.crossedHomeUtc !== null}
    {@const sinceCrossing =
      formatDwell(person.sinceCrossedHomeSeconds) +
      (deservesTimestamp(person.sinceCrossedHomeSeconds)
        ? ` (since ${formatTimestamp(person.crossedHomeUtc)})`
        : '')}
    {@const crossedAt = formatTimestamp(person.crossedHomeUtc)}
    {@const age =
      formatAge(person.ageSeconds) +
      (deservesTimestamp(person.ageSeconds)
        ? ` (at ${formatTimestamp(person.lastSeenUtc)})`
        : '')}
    <!-- State lives on the card, not just the dot, so anything inside can pick up the colour. -->
    <li class="card" class:stale={person.isStale} data-state={person.state}>
      <div class="head">
        <span class="who">
          <span class="dot"></span>
          <span class="name">{person.name}</span>
          <!-- A hint, not a headline: small and faint so it never competes with the name or the
               state. The color pairs up a group when there is more than one. Two colors cover any
               household this is meant for; a third group would share the first one's. -->
          {#if person.togetherGroup !== null}
            <span
              class="together"
              data-group={person.togetherGroup % 2}
              title={togetherTitle(person.togetherWith)}
            >
              <svg viewBox="0 0 24 24" aria-hidden="true">
                <circle cx="9" cy="7" r="4" />
                <path d="M3 21v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2M16 3.13a4 4 0 0 1 0 7.75M21 21v-2a4 4 0 0 0-3-3.85" />
              </svg>together{#if formatShortDuration(person.togetherSeconds)}<span class="together-for"
                  >{formatShortDuration(person.togetherSeconds)}</span
                >{/if}
            </span>
          {/if}
        </span>

        {#if preference && onTogglePerson}
          <button
            class="bell"
            class:on={preference.enabled}
            onclick={() => onTogglePerson(preference)}
            aria-pressed={preference.enabled}
            title={preference.enabled
              ? `Stop notifying me about ${person.name}`
              : `Notify me about ${person.name}`}
          >
            <svg viewBox="0 0 24 24" aria-hidden="true">
              <path
                d="M18 8a6 6 0 1 0-12 0c0 7-3 8-3 8h18s-3-1-3-8"
                fill={preference.enabled ? 'currentColor' : 'none'}
                stroke="currentColor"
                stroke-width="1.7"
                stroke-linejoin="round"
              />
              <path
                d="M13.7 20.5a2 2 0 0 1-3.4 0"
                fill="none"
                stroke="currentColor"
                stroke-width="1.7"
                stroke-linecap="round"
              />
            </svg>
          </button>
        {/if}
      </div>

      <p class="state">
        {stateLabel(person.state)}
        {#if person.state !== 'Home' && shownDistance !== null}
          <span class="distance">{formatDistance(shownDistance)}</span>
        {/if}
        <!-- The same rule as "Arrived" below once a phone goes quiet: when they crossed is still
             known, but a running duration would assert they are still on that side of it. -->
        {#if crossed}
          {#if person.state === 'Home'}
            <span class="distance">{person.isStale ? `since ${crossedAt}` : `for ${sinceCrossing}`}</span>
          {:else}
            <span class="distance">{person.isStale ? `left ${crossedAt}` : `out ${sinceCrossing}`}</span>
          {/if}
        {:else if settled && person.state === 'Home'}
          <!-- No crossing seen yet, which is only someone who has not left home since this was
               added. At home the current stop is the nearest thing to an arrival time. -->
          <span class="distance">{person.isStale ? `since ${arrived}` : `for ${dwell}`}</span>
        {/if}
      </p>

      {#if moving || (settled && person.state !== 'Home') || person.travelSeconds !== null}
        <p class="travel">
          {#if moving}
            <span class="moving">On the move</span>
          {:else if settled && person.state !== 'Home'}
            <span class="muted">
              {person.isStale ? `Arrived ${arrived}` : `Stopped for ${dwell}`}
            </span>
          {/if}
          {#if person.travelSeconds !== null}
            {#if moving || (settled && person.state !== 'Home')}<span class="sep">&middot;</span>{/if}
            <!-- The "~" says this estimate is carried from an earlier fix at the same spot, because the
                 latest one could not be routed. Honest about what we could and could not calculate,
                 and short-lived, since a fix that routes replaces it. -->
            {person.travelEstimateHeld ? '~' : ''}{formatTravel(person.travelSeconds)}
          {/if}
        </p>
      {/if}

      <p class="meta">
        {age}
        <!-- Still said in words rather than left to styling, because a card that only looked
             different would read as "switched off". But it follows the time and shares its colour:
             iPhones cannot check in while stationary, so this is the ordinary state of things for
             half the household rather than a fault worth colouring like one. -->
        {#if person.isStale && person.ageSeconds !== null}
          <span class="sep">&middot;</span>not checking in
        {/if}
        <!-- Dropped once a phone goes quiet. Everything else on the card was true when it was
             measured and stays true until contradicted, but a battery only ever falls, so an old
             reading is not stale information, it is wrong information. -->
        {#if person.batteryPercent !== null && !person.isStale}
          <span class="sep">&middot;</span>{#if person.isCharging}<!--
            Drawn rather than typed. U+26A1 is a colour emoji on every platform that ships an emoji
            font, and the monochrome alternatives are missing often enough to leave a tofu box, so
            this follows the bell and the drag handle in being inline SVG on currentColor.
          --><svg class="bolt" viewBox="3 1 16 22" aria-label="charging" role="img">
              <path d="M13 2 4 14h6l-1 8 9-12h-6l1-8z" fill="currentColor" />
            </svg>{/if}{Math.round(person.batteryPercent)}% battery
        {/if}
      </p>
    </li>
  {/each}
</ul>

<style>
  .board {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 0.7rem;
  }

  /* A card per person, so extra detail can be added later without the rows running together. */
  .card {
    padding: 0.85rem 0.95rem;
    border: 1px solid var(--line);
    border-radius: 0.7rem;
    background: var(--surface);
  }

  .head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.75rem;
  }

  .who {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    min-width: 0;
  }

  /* Declared on the card rather than the dot, so the dot and the movement text can both read it and
     cannot drift apart. Unknown falls through to muted. */
  .card {
    --state-color: var(--muted);
  }

  .card[data-state='Home'] {
    --state-color: var(--home);
  }

  .card[data-state='Nearby'] {
    --state-color: var(--nearby);
  }

  .card[data-state='Away'] {
    --state-color: var(--away);
  }

  .dot {
    width: 0.7rem;
    height: 0.7rem;
    border-radius: 50%;
    flex-shrink: 0;
    background: var(--state-color);
  }

  /* A stale card stays at full brightness. Dimming it looks like the person has been disabled, when
     all that has happened is that their phone stopped talking to us. The dot keeps its colour but
     goes hollow, which reads as "this was true a while ago". */
  .card.stale .dot {
    background: transparent;
    box-shadow: inset 0 0 0 0.14rem var(--state-color);
  }

  .name {
    font-weight: 600;
    font-size: 1.05rem;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .together {
    --group: var(--together-0);
    flex-shrink: 0;
    display: inline-flex;
    align-items: center;
    gap: 0.25em;
    padding: 0.1em 0.5em;
    border-radius: 999px;
    font-size: 0.72rem;
    color: color-mix(in srgb, var(--group) 80%, var(--muted));
    background: color-mix(in srgb, var(--group) 12%, transparent);
  }

  .together[data-group='1'] {
    --group: var(--together-1);
  }

  .together-for {
    margin-left: 0.25em;
    opacity: 0.75;
    font-variant-numeric: tabular-nums;
  }

  .together svg {
    width: 1em;
    height: 1em;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
    stroke-linejoin: round;
  }

  /* Small and clearly bounded, because this sits on a screen meant for glancing at and a
     mis-tap would silently change someone's notifications. */
  .bell {
    flex-shrink: 0;
    width: 2.1rem;
    height: 2.1rem;
    padding: 0.35rem;
    border: 1px solid var(--line);
    border-radius: 0.5rem;
    background: var(--bg);
    color: var(--muted);
    display: grid;
    place-items: center;
  }

  .bell.on {
    color: var(--home);
    border-color: var(--home);
  }

  .bell svg {
    width: 100%;
    height: 100%;
  }

  .state {
    margin: 0.5rem 0 0;
    font-size: 0.95rem;
  }

  .distance {
    color: var(--muted);
  }

  .distance::before {
    content: '\00b7';
    margin: 0 0.35rem;
  }

  .travel {
    margin: 0.15rem 0 0;
    font-size: 0.9rem;
    font-weight: 500;
  }

  /* The card's own state colour, so movement reads against where they are rather than as a separate
     thing to decode. Safe now that no state is red: motion in red looked like a fault. */
  .moving {
    color: var(--state-color);
  }

  .muted {
    color: var(--muted);
  }

  .meta {
    margin: 0.15rem 0 0;
    font-size: 0.8rem;
    color: var(--muted);
    font-variant-numeric: tabular-nums;
  }

  /* Sized against the cap height of the digits beside it rather than against the font size, since a
     glyph filling the em box reads as too small next to text. Inherits the meta colour, so it stays
     as quiet as the number it qualifies.
     The viewBox carries a one-unit margin around the path: cropped exactly to the path, the sharp
     rightmost vertex sat on the boundary and antialiasing shaved it, which looked like clipping.
     These values are therefore 22/20 and 16/14 of the drawn size to leave that margin outside it. */
  .bolt {
    height: 0.857em;
    width: 0.623em;
    margin-right: 0.22em;
    vertical-align: -0.06em;
  }

  .sep {
    margin: 0 0.35rem;
  }
</style>
