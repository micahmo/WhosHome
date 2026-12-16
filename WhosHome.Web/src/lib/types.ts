/** Mirrors PresenceState on the server. */
export type PresenceState = 'Unknown' | 'Home' | 'Nearby' | 'Away'

/**
 * Mirrors PresenceView on the server. Deliberately carries no coordinates: there is nothing
 * here that could be used to draw a map, which is the whole point of the app.
 */
export interface PresenceView {
  personId: number
  name: string
  state: PresenceState
  /** Straight-line distance from home, and the only thing `state` comes from. */
  distanceMeters: number | null
  /** Driving time home when routing gave a trustworthy answer. Null is normal. */
  travelSeconds: number | null
  /** Driving distance home. Shown in preference to `distanceMeters`; null falls back to it. */
  travelMeters: number | null
  /** `travelSeconds` is carried from an earlier fix at the same stop, not the latest one, because
   * the latest could not be routed. Shown with a leading "~". */
  travelEstimateHeld: boolean
  /** The latest fix showed real movement rather than GPS drift. */
  isMoving: boolean
  /** How long they have been in one spot. Null while moving. */
  stationarySeconds: number | null
  /** When the current stop began. Sent absolute so clock skew cannot shift it. */
  stationarySinceUtc: string | null
  /** When they last crossed the home radius: arrival while home, departure while out. Near home
   * and away share one side of the line. Null until a crossing has been seen. */
  crossedHomeUtc: string | null
  /** Seconds since `crossedHomeUtc`. */
  sinceCrossedHomeSeconds: number | null
  /** When the device last made contact, by position or heartbeat. Pairs with ageSeconds. */
  lastSeenUtc: string | null
  /** Seconds since the device last made contact, or null if it never has. */
  ageSeconds: number | null
  /** The device has gone quiet entirely, heartbeats included, so the state shown is history. */
  isStale: boolean
  /** Everyone out at the same place as this person, in board order. Empty at home. */
  togetherWith: string[]
  /** Which group of people out together this is, from zero in board order, for the chip's color. */
  togetherGroup: number | null
  /** How long they have been out together. Null when togetherWith is empty. */
  togetherSeconds: number | null
  batteryPercent: number | null
  /** Whether the phone was charging. Null when the device did not say. */
  isCharging: boolean | null
}

export interface Session {
  personId: number
  name: string
}

/** Whether this person hears about that person. Defaults to on for everyone but yourself. */
export interface NotificationPreference {
  personId: number
  name: string
  isSelf: boolean
  enabled: boolean
}

export interface PersonSummary {
  id: number
  name: string
  deviceId: string
  /** When they last had the board on screen, and on how many separate days since tracking began. */
  lastOpenedUtc: string | null
  daysOpened: number
  /** The live setup link, or nulls when there is none or it has expired. Returned with the
   * person so the admin page survives a refresh without minting a replacement. */
  code: string | null
  setupUrl: string | null
  expiresUtc: string | null
}

export interface SetupLink {
  code: string
  expiresUtc: string
  setupUrl: string
}

/**
 * What the device page shows a signed-in member about their own phone. No token: the session says
 * who is asking, and the server only ever answers for that person.
 */
export interface DeviceConfig {
  name: string
  /** Applies the current recommended settings, computed for the platform making this request. */
  traccarUrl: string
  /** Starts tracking. Separate, because applying settings does not start it. */
  startUrl: string
  ingestUrl: string
  /** When their phone last made contact, so the page can show whether any of this took effect. */
  lastSeenUtc: string | null
}

/** What the setup page shows someone. Fetched with an unguessable token, not a session. */
export interface SetupInfo {
  name: string
  code: string | null
  ingestUrl: string
  /** Ready-made org.traccar.client:// link that configures the app in one tap. */
  traccarUrl: string
  expiresUtc: string
}
