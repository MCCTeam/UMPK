# Changelog

This file records notable changes to UMPK.

## 0.10.0-beta.2 - 2027-01-01

### Fixed

- Announce the chat session on 1.19.3 and later when a server sends another play packet before the join packet. A key request that started too early could leave chat unsigned until a later message.

## 0.10.0-beta.1 - 2026-12-31

### Changed

- `ClientChannels.SendAsync` throws `ProtocolViolationException` when a plugin sends a play message while the server has the client in the configuration phase (1.20.2 and later). This happens each time a proxy moves the player to another server. UMPK sends nothing and does not hold the message. Send it again after `PhaseChanged` reports play.

### Fixed

- Keep signed chat working after a proxy such as Velocity moves the player to another server. On 1.19.4 and later, each join packet now starts a new chat session and announces the player's key to the new server.
- Clear the last-seen messages and the signature cache on each join packet on 1.19.3 and later, as vanilla does.
- Announce the chat session on 26.2 and later only when the join packet has the online-mode flag.
- Stop the disconnect when a plugin sends a message during a server switch on 1.20.2 and later.
- Announce plugin channels that change during a server switch when play returns.

## 0.10.0-beta - 2026-12-29

### Added

- Mine and place blocks like the vanilla client on all 50 supported protocols. UMPK calculates break times from measured block hardness, tool rules and player state. It sends the arm swing for a placement at the same point as vanilla.
- Add `DigBlockInViewAsync`, `DigBlockInViewVerifiedAsync` and `LookAtLocalAsync`, and expose the player's eye position and height through `SelfEyePosition` and `SelfEyeHeight`.
- Add version entries for Minecraft Java 26.1.1 and 26.1.2 (protocol 775).

### Changed

- On 26.3, `SendPositionAsync` completes when it records the request, and the next client tick sends the position. The 26.3 server disconnects a client that sends two positions in one tick. Earlier versions still send each position immediately.
- `DigOutcome.NotBroken` also covers a block that the player can never break. Examples are bedrock, and a block that Adventure mode does not let the held item break.
- The player size and eye height constants in `PlayerReach`, `PhysicsConstants` and `SqueezeLane` now have the exact vanilla values. The compiler copies constants into the code that uses them, so rebuild your project against this version.

### Fixed

- Stop the disconnect when a sign editor opens on 1.14 through 1.19.4.
- Read chunk sections with more than 256 different block states on 1.13 through 1.13.2.
- Report `ConnectionClosedException` instead of `ArgumentOutOfRangeException` when a session closes during a packet write.
- Report a confirmed respawn when the respawn arrives at the same time as the end of the wait on a busy machine.

## 0.9.0-beta.7 - 2026-10-11

- Reduce packet-processing allocations with cached session capabilities and callbacks, static border updates, and indexed applier dispatch.
- Initialize only the requested protocol descriptor during version lookup.
- Read buffered frames before creating timeout resources and decode only the requested sound name.

## 0.9.0-beta.6 - 2026-10-10

- Support encrypted offline login without session authentication on Minecraft 1.20.5+ and report authentication separately from encryption.
- Renew Microsoft access tokens during certificate renewal, using the Minecraft token expiry and retaining refresh tokens when no replacement is returned.
- Refresh certificates at their renewal time and serialize concurrent session refreshes.

## 0.9.0-beta.5 - 2026-10-09

- Use the platform AES-CFB8 provider for ARM32 processes while preserving the existing cipher selection on other architectures and the explicit software fallback.

## 0.9.0-beta.4 - 2026-09-30

- Replace the built-in HTTP CONNECT and SOCKS negotiation code with QuickProxyNet while preserving UMPK's proxy factory API and transport lifetime.
- Preserve graceful proxy transport shutdown across operating systems instead of inheriting QuickProxyNet's abortive socket-close default.

## 0.9.0-beta.3 - 2026-09-30

- Add weather snapshots and change events, dropped-item stack snapshots, and caller-supplied verified-navigation options for MCC integrations.
- Correct the NuGet package readme to list Minecraft Java 26.3 (protocol 777) as the newest supported version.

## 0.9.0-beta.2 - 2026-09-22

- Add Minecraft Java 26.3 (protocol 777) support and update affected packet codecs.

## 0.9.0-beta.1 - 2026-09-12

- First public beta release.
