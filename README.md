# deskface

A one-bit Mac face on the Hagibis 3.5" panel that shows what Claude Code is doing on this PC and on any machines it can reach over ssh.

| Mood | Face |
| --- | --- |
| needs you | Wide eyes, flashes, rests on a dark screen; a balloon says permission or question |
| failed | Crossed eyes, a tear and a bomb: the turn ended on an API error |
| done | Confetti, then smiles and winks, for 10 minutes or until you click the panel |
| working | Reads along, tongue out when concentrating |
| nothing to say | Sleeps, then flying toasters after 20 s |

The most urgent mood wins, in that order. The title bar names the project. With several sessions there is a small Mac for each at the bottom right, its screen showing how that one is doing; the one being shown stands up. A dotted Mac is a machine out of reach.

## How it is driven

- A native Windows program, no browser. It finds the panel by its hardware id (`DRS2555`), covers it, and checks once a second that it still does. Other windows that open there are moved to the main screen.
- `deskface.exe` is a watchdog that starts at sign-in and restarts the face when it crashes or freezes.
- Sessions come from the status files Claude Code keeps in `~/.claude/sessions`. No hooks or Claude settings are involved. These files are undocumented, so a Claude Code update could change them; `claude agents --json` is the documented view of the same fields.
- Other machines, one ssh host name a line in `%LOCALAPPDATA%\deskface\hosts.txt`, are read over ssh by `src/watch.py`, which runs from memory. Nothing is installed there. It sends session id, folder, status and how the last turn ended, never prompts or replies.

## Use

    .\install.ps1            build, install to %LOCALAPPDATA%\deskface, start now and at sign-in
    .\install.ps1 -Remove    take it out again

Needs the .NET 10 SDK to build and nothing to run. The log is `%LOCALAPPDATA%\deskface\deskface.log`.
`deskface.exe --shots folder` draws every mood to a file. Reinstall or sign in again after changing `hosts.txt`.
