# Architecture

This document explains the design. The [README](../README.md) covers setup, releases and the relay.

## Parts

| Part | Role |
| --- | --- |
| `src/RemoteSoft.App` | WPF user interface, screen sharing and input handling (Windows only) |
| `src/RemoteSoft.Core` | Supabase calls, permission checks, input parsing and updates |
| `installer` | Inno Setup script for `RemoteSoft-Setup.exe` |
| `tests/RemoteSoft.Core.Tests` | Unit tests |
| `supabase/migrations` | Database schema |
| `supabase/functions` | Edge Function for the relay |
| `supabase/tests` | Database tests for a local PostgreSQL |

Supabase handles sign-in, device records, connection requests and the exchange of connection details. Screen images and input never pass through the database.

## Streaming and control

The app uses WebRTC through Microsoft Edge WebView2.

- WebView2 contains Edge's own WebRTC: encryption (DTLS-SRTP), congestion control, screen capture and video codecs.
- Its runtime is part of Windows 11 and is installed on most Windows 10 PCs. The app shows a message when it is missing.
- A C# WebRTC library would need separate video codecs and more code.

STUN finds a direct route between the PCs. When a network blocks direct connections, a TURN server relays the encrypted traffic. The Edge Function `ice-servers` gives relay passwords to the two PCs of an accepted request; the long-term key stays in its secrets. Without a relay the app still tries a direct connection.

Mouse and keyboard actions travel over the same encrypted connection. Keys are sent as physical keys, so the controlled PC uses its own keyboard layout. If the app cannot tell which screen is shared, the session stays view-only.

Text copied on the controlling PC is sent only when the person presses Ctrl+V or Shift+Insert in the session, just before that key. Nothing is sent when they only copy, and the shared PC never sends its clipboard. Files and pictures are not supported.

## Connection flow

1. A makes a new signing key for this request and sends the public half with it.
2. B's app shows who is asking. Only pressing Accept creates an approval, kept in B's memory.
3. B's app makes its own key and sends the public half with the answer.
4. A sends one signed WebRTC offer.
5. B's app checks the offer against its approval, starts sharing, and sends one signed answer.
6. A's app checks the answer's signature before connecting.
7. Either person can stop at any time. B always sees that the screen is shared.

## Security rules

- A device address is an identifier, not a secret.
- An `accepted` status in the database allows nothing by itself. `ControlApproval` on the receiving PC must agree. It works once, for one request, for 60 seconds, and is lost when the app closes.
- Input is played only on the PC that accepted, only during a connected session. Every message is checked and unknown ones are dropped. Ending the session releases all held keys and buttons.
- The offer and answer contain the WebRTC certificate fingerprints. Signing them ties the encrypted connection to the two apps that made and accepted the request, so changed connection details are refused.
- Both apps report a running session to the database every 30 seconds, and each app ends it when the two hours of the person in control are used up. A changed app on one side cannot make it longer. Two changed apps, or a second account, can.
- Email addresses are not confirmed, so the address in a request does not prove who is asking. The request dialog says so.
- Known weakness: the apps exchange public keys through Supabase, so someone who controls the Supabase project could swap them while a request is being made.
- The app uses only the Supabase publishable key. Service-role keys never belong in the app or repository.
- Updates come only from this repository's GitHub releases over HTTPS. The app compares the file with the SHA-256 that GitHub lists for it, and runs it only after the person presses **Update** and never during a session. Someone who controls the GitHub account could still publish a harmful update.
- There is no unattended access.
- RemoteSoft runs without administrator rights unless the person at that PC restarts it with **Allow installs on this PC**. Windows asks them first, and the permission dialog shows a warning. UAC prompts stay on Windows' protected desktop, which RemoteSoft can neither show nor control.
- The viewer catches keys only while its window is in front, only during a session, and stores nothing. Input played by RemoteSoft is marked, so it is never caught and sent back.
