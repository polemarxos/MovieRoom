<p align="center"><img src="docs/icon-256.png" width="128" alt="MovieRoom icon"></p>

# MovieRoom

Watch movies together with friends, each on their own Windows PC, in perfect sync, with subtitles, chat and voice.

## Features

- **Rooms with a code.** The host opens a room and shares its 8-letter code (like `K7PQ-2XMD`) or an invite link. Friends type it in and they're in.
- **Rooms list.** The Join window shows the rooms on your local network, the rooms you joined before (while they are open) and rooms their hosts listed publicly.
- **No router settings.** The host's app asks the router to open a port by itself (UPnP). If that's switched off, the two apps open a direct path through both routers, over UDP and TCP, IPv4 and IPv6, or the host connects back to the guest. Nothing is sent through a server: video, chat and voice go straight between the PCs.
- **Two ways to watch**
  - **Stream:** the host's PC sends the movie. Friends don't need the file; the host's upload speed decides the quality.
  - **Sync:** everyone has the same file. Only play, pause and seeking are shared, so it needs almost no internet. MovieRoom checks that everyone picked the same file.
- **Subtitles for everyone.** The host loads a subtitle file (`.srt`, `.ass`, `.vtt`...) or picks a subtitle track inside the movie, and everyone sees it. Greek and other non-UTF-8 subtitle files are converted automatically. Each viewer sets their own size, colour, outline, height and timing.
- **Always in sync.** Small drifts are corrected by playing a little faster or slower (you can't hear it); big ones with a jump.
- **Chat, voice and reactions.** Text chat, push-to-talk voice (hold **V** or the mic button), and emoji reactions that float over the video. Messages like "Maria paused at 1:02:14" show who did what.
- **Host tools.** Only-the-host-controls mode, a ready check that starts the movie when everyone is ready, auto-pause while someone is still loading, a room password, and a playlist.
- **Private.** Every connection is encrypted (ECDH + AES-256-GCM) and must prove it knows the room code and password.
- **Your own signalling server.** Keep a list of servers (ntfy.sh and your own), test them, and share them with friends by export/import. A one-line install script for Ubuntu servers is included.

## Screenshots

![The room: video, controls and the playlist](docs/screenshots/1-room.png)
![Chat, reactions and messages over the movie](docs/screenshots/2-chat.png)
![Joining: the rooms list](docs/screenshots/3-join.png)
![Hosting a room](docs/screenshots/4-host.png)
![Each viewer's own subtitle style](docs/screenshots/5-subtitles.png)
![Full screen](docs/screenshots/6-fullscreen.png)
![Signalling servers: add, edit, test, import and export](docs/screenshots/7-servers.png)
![Settings](docs/screenshots/8-settings.png)

## Download

Get `MovieRoom-Setup-x.y.z.exe` (installer: own folder, Start menu entry, uninstall from Windows Settings) or `MovieRoom-win-x64.zip` (portable: unzip it into a folder of its own). The zip: from the [Releases](https://github.com/polemarxos/MovieRoom/releases) page, unzip it to a folder you can write to (for example Documents) and run `MovieRoom.exe`. No .NET installation is needed. MovieRoom updates itself.

On first use MovieRoom downloads the free [mpv](https://mpv.io) player (about 35 MB) from GitHub into a `tools` folder next to `MovieRoom.exe`.

When you host a room for the first time, Windows asks whether MovieRoom may use the network: allow it, or friends can't connect.

## How to use

1. Type your name and click **Host a room**. Choose Stream or Sync, a room name and optionally a password. Choose whether the room is shown on your network and in the public list.
2. Add movies in the **Playlist** tab (or drag them onto the window).
3. Click **Invite** and send the copied message to your friends.
4. Friends click **Join a room** and pick the room in the list, or paste the code or the invite.
5. Pick subtitles with the **CC** button, then press play. Everyone starts at the same moment.

| Key | Action |
| --- | --- |
| Space / click on the video | Play / pause (for everyone) |
| ← / → | Back / forward 10 seconds |
| ↑ / ↓, mouse wheel | Volume |
| F, double-click | Full screen (move the mouse to the bottom to see the controls) |
| M | Mute |
| Enter | Chat |
| V (hold) | Talk (can be changed in Settings) |

## When friends can't connect

- MovieRoom tries, in this order: the host's addresses (local network, IPv6, the port the host's router opened), then at the same time a UDP path through both routers, a TCP path through both routers, and the host connecting back to the guest.
- If none works: turn on **UPnP** in either router, or let the other person host.
- Mobile internet and some providers (CGNAT) are the strictest; IPv6 often still works there.
- Details of every attempt are in `%APPDATA%\MovieRoom\log.txt` (Settings > Open log folder).
- Joining from the same network (LAN) always works.
- Phones with MovieRoom for Android can join PC rooms (and host their own) even on mobile data: the UDP path through both routers works there. Chat and syncing stay quick while the movie streams, because movie data always waits behind messages, and the movie keeps flowing even when the line loses a few packets.
- If the signalling service (ntfy.sh, used only to swap addresses at the start, encrypted) can't be reached, use the invite link instead of the code.

## Your own signalling server (optional)

MovieRoom uses the free public service [ntfy.sh](https://ntfy.sh) only for the first moment of joining: the host posts its addresses there (encrypted with the room code) and the guest reads them. The movie, chat and voice never go through it. If you prefer not to depend on ntfy.sh, you can run your own ntfy on any Ubuntu/Debian server (for example a free Oracle Cloud server) with one command.

**1. Install** - on the server, run:

```
curl -fsSL https://raw.githubusercontent.com/polemarxos/MovieRoom/main/server/install-ntfy.sh | sudo bash
```

To use another port than 8085:

```
curl -fsSL https://raw.githubusercontent.com/polemarxos/MovieRoom/main/server/install-ntfy.sh | sudo bash -s -- 9000
```

The script installs ntfy from its official package source (Intel/AMD and ARM), writes short-lived settings with limits against abuse, starts it on every boot, opens the port in the server's firewall, checks that it works, and at the end prints the address to use. It is safe to run again.

**2. Open the port in your cloud provider** - on Oracle Cloud: *Networking > Virtual cloud networks > your VCN > Security Lists > Default Security List > Add Ingress Rules*, with Source CIDR `0.0.0.0/0`, IP Protocol `TCP`, Destination Port Range `8085`. Other providers have a similar firewall page.

**3. Check** - open `http://YOUR-SERVER-IP:8085` in a browser; the ntfy page should appear.

**4. Use it** - in MovieRoom open *Settings*, press **Servers**, then **Add**: give it a name and the address `http://YOUR-SERVER-IP:8085`, press **Test**, then **Use this**. You can keep several servers in the list (ntfy.sh stays there) and switch between them from the drop-down in Settings. Everyone in the room must use the same server.

To give your friends your server, press **Export** in the Servers window and send them the file; they press **Import** and choose it (only the server list is in the file, no other settings).

Plain `http` is fine here: everything MovieRoom posts is encrypted with the room code. Your server's address is only saved in each PC's settings (`%APPDATA%\MovieRoom`), never in this repository.

**Remove it** later with:

```
curl -fsSL https://raw.githubusercontent.com/polemarxos/MovieRoom/main/server/install-ntfy.sh | sudo bash -s -- --uninstall
```

## Building

```
dotnet build MovieRoom/MovieRoom.vbproj
dotnet test tests/MovieRoom.Tests/MovieRoom.Tests.vbproj
```

VB.NET, .NET 10, Windows Forms. The tests cover the network protocol, encryption, sync, streaming and the room logic with a real host and guests on one PC.

## Licence

MIT. mpv is downloaded separately and is licensed under the GPL/LGPL.
