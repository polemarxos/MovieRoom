<p align="center"><img src="docs/icon-256.png" width="128" alt="MovieRoom icon"></p>

# MovieRoom

Watch movies together with friends, each on their own Windows PC, in perfect sync, with subtitles, chat and voice.

## Features

- **Rooms with a code.** The host opens a room and shares its 8-letter code (like `K7PQ-2XMD`) or an invite link. Friends type it in and they're in.
- **No router settings.** The host's app asks the router to open a port by itself (UPnP). If that's switched off, both apps punch a direct path through the two routers. Nothing is sent through a server: video, chat and voice go straight between the PCs.
- **Two ways to watch**
  - **Stream:** the host's PC sends the movie. Friends don't need the file; the host's upload speed decides the quality.
  - **Sync:** everyone has the same file. Only play, pause and seeking are shared, so it needs almost no internet. MovieRoom checks that everyone picked the same file.
- **Subtitles for everyone.** The host loads a subtitle file (`.srt`, `.ass`, `.vtt`...) or picks a subtitle track inside the movie, and everyone sees it. Greek and other non-UTF-8 subtitle files are converted automatically. Each viewer sets their own size, colour, outline, height and timing.
- **Always in sync.** Small drifts are corrected by playing a little faster or slower (you can't hear it); big ones with a jump.
- **Chat, voice and reactions.** Text chat, push-to-talk voice (hold **V** or the mic button), and emoji reactions that float over the video. Messages like "Maria paused at 1:02:14" show who did what.
- **Host tools.** Only-the-host-controls mode, a ready check that starts the movie when everyone is ready, auto-pause while someone is still loading, a room password, and a playlist.
- **Private.** Every connection is encrypted (ECDH + AES-256-GCM) and must prove it knows the room code and password.

## Download

Get `MovieRoom-win-x64.zip` from the [Releases](https://github.com/polemarxos/MovieRoom/releases) page, unzip it to a folder you can write to (for example Documents) and run `MovieRoom.exe`. No .NET installation is needed. MovieRoom updates itself.

On first use MovieRoom downloads the free [mpv](https://mpv.io) player (about 35 MB) from GitHub into a `tools` folder next to `MovieRoom.exe`.

When you host a room for the first time, Windows asks whether MovieRoom may use the network: allow it, or friends can't connect.

## How to use

1. Type your name and click **Host a room**. Choose Stream or Sync, optionally a password.
2. Add movies in the **Playlist** tab (or drag them onto the window).
3. Click **Invite** and send the copied message to your friends.
4. Friends click **Join a room** and paste the code or the invite.
5. Pick subtitles with the **CC** button, then press play. Everyone starts at the same moment.

| Key | Action |
| --- | --- |
| Space / click on the video | Play / pause (for everyone) |
| ← / → | Back / forward 10 seconds |
| ↑ / ↓, mouse wheel | Volume |
| F, double-click | Full screen |
| M | Mute |
| Enter | Chat |
| V (hold) | Talk (can be changed in Settings) |

## When friends can't connect

- Turn on **UPnP** in the host's router, or let the friend host instead.
- Some internet providers put routers behind their own network (CGNAT). Then direct connections can fail; IPv6 usually still works.
- Joining from the same network (LAN) always works.
- If the signalling service (ntfy.sh, used only to swap addresses at the start, encrypted) can't be reached, use the invite link instead of the code.

## Building

```
dotnet build MovieRoom/MovieRoom.vbproj
dotnet test tests/MovieRoom.Tests/MovieRoom.Tests.vbproj
```

VB.NET, .NET 10, Windows Forms. The tests cover the network protocol, encryption, sync, streaming and the room logic with a real host and guests on one PC.

## Licence

MIT. mpv is downloaded separately and is licensed under the GPL/LGPL.
