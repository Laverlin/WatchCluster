# Open watch face API, limited by Device ID

The watch face endpoint has no authentication. It used to require one API key shared by every user, but a key shipped in or typed into a watch app can't be kept secret, and Connect IQ has no way to prove that a request comes from the real app. The endpoint is read-only and holds no per-user data, so a caller can only cost us upstream API usage. We removed the key and instead require a Device ID, allowing each one a request every 5 seconds and 300 per 24 hours.

## Considered options

- **Keep the key, or build one into the app**: anyone can read it, and users have to type it in.
- **Per-install registration with server-issued tokens**: allows revocation, but still doesn't prove the caller is genuine and needs a token store and client changes. Reconsider it if monitoring shows abuse.

## Consequences

- Device IDs are easy to invent, so these limits stop mistakes and careless callers, not a determined script. Limits per IP address belong on the proxy, not in this API.
- `apiToken` is ignored whatever its value, because released watch faces keep sending it.
- A missing Device ID gets 400, never 403: `ya-twf` stops calling after a 403 until the user changes its settings.
- Watches that can't supply an ID send `unknown` or `null`. These are accepted, and all such watches share one set of limits.
- 300 is just above the 288 requests a day that Garmin's 5-minute background limit allows.
- Counts are kept in memory, so they reset on restart and each replica counts separately.
