# Changelog

## 1.3.4

- New installer, `MovieRoom-Setup-1.3.4.exe`: puts MovieRoom in its own folder (only for you, no administrator needed for the install), with a Start menu entry and an uninstaller. The zip is still there; both update themselves.

## 1.3.3

- Fixed: through both routers over UDP (for example to a phone on mobile data) the movie could arrive at only a few KB/s, so the friend's player stopped. A lost packet no longer slows the connection to a crawl: on a line like mobile data the movie now arrives about 20 times faster, while chat and syncing stay quick.

## 1.3.2

- Fixed: when friends were connected through both routers over UDP (for example a phone on mobile data), chat, play/pause and syncing could lag by several seconds while the movie was streaming (a 7-second ping). The movie data now waits its turn, so messages go first and the ping stays near the real delay of the line.

## 1.3.1

- Fixed: adding or editing a server saved only its name and left the address empty.
- Servers list: **Export** saves your servers to a file and **Import** adds servers from such a file (only the servers, no other settings), handy to give your friends your server.
- The "Downloading the update..." text is now easy to read (it was drawn faded).

## 1.3.0

- Signalling servers list: in Settings, choose the server from a list, and with **Servers** add, edit, remove and test servers (for example your own ntfy server next to ntfy.sh).
- Your own server can use plain `http://` (for example `http://YOUR-SERVER-IP:8085`); an address typed without `http://` is completed for you.
- Test button checks that a server answers before you use it.

## 1.2.1

- Full screen: the control bar is hidden and shows only when you move the mouse to the bottom of the screen; it hides again when the mouse leaves. It now floats over the picture, so the video no longer jumps when it appears.

## 1.2.0

- The path through both routers over UDP now works on every Windows (it needed Windows 11 before, and on many PCs it never ran). It also uses the very connection the routers opened, which gets through more routers.
- Router port opening (UPnP) tries every router that answers and every internet connection inside it. Many DSL routers list an unused connection first and refused before ("Not available Action").
- The log says which path connected, or why none did.

## 1.1.0

- Joining works through many more routers: when the normal connection is blocked, MovieRoom now also connects over UDP through both routers (QUIC, Windows 11), tries IPv6, and lets the host connect back to the guest (the guest's router is asked to open a port too). Before, only TCP was tried, which many routers block.
- The Join window lists available rooms: rooms on your local network appear by themselves, rooms you joined before show up while they are still open, and rooms whose host chose to list them publicly.
- New in "Host a room": a room name, "Show the room to people on my network" and "Show the room in the public list".
- A clearer message when joining fails: whether the host's app answered at all, and what helps.
- When the host closes a room, it disappears from the lists right away.

## 1.0.0

- First version: watch a movie together with friends, in sync.
- Host a room and share an 8-letter code or an invite link. No router settings needed: the app opens a port with UPnP, or connects the two PCs directly through both routers.
- Two ways to watch: Stream (the host's PC sends the movie, friends need no file) or Sync (everyone has the same file; only play, pause and seeking are shared).
- Subtitles chosen by the host appear for everyone: a subtitle file (Greek and other non-UTF-8 files are converted) or a subtitle track inside the movie. Each viewer sets their own size, colour, height and timing.
- Text chat, push-to-talk voice chat, floating emoji reactions and messages such as "Maria paused at 1:02:14".
- Host-only controls, a ready check that starts the movie when everyone is ready, auto-pause while someone is loading, room password, encrypted connections.
- Playlist with several movies, played one after another.
- The mpv player is downloaded into the "tools" folder next to the app on first use.
