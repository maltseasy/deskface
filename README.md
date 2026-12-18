# deskface

What Claude Code is doing, in large type on the Hagibis 3.5" panel: on this PC and on any machines it can reach over ssh.

The usual screen is a list of the chats. Those at work are large and bright: project, how long it has been at it, chat title, machine. Those that ended in the last 2 hours are small and grey along the bottom, failures first with the reason in orange. With nothing at work, the ended ones get the room. A single chat at work leads the screen, and has all of it when nothing else is listed and every machine is in reach. More than four at work get one line each.

A thin light runs along the rule under each chat that is working, so a still screen means nothing is happening. Orange is the only colour and says one of two things: a chat needs you (orange ground; a second one waiting at the same time is a row in the list with its question in orange) or a turn failed ("API error" in orange).

One chat takes the whole screen when something happens to it:

| When a chat | The screen | For |
| --- | --- | --- |
| needs you | Orange, with the project and "permission?" or "question?"; two swells of light as it arrives | 20 s, then 10 s of every 30 until you answer. In between it is an orange band across the top of the list |
| fails | The project, and "API error" in orange: the turn ended on an API error | 10 s |
| finishes | The project and "done", with how long it took | 7 s |

Finishing only counts when deskface saw the chat work for a minute or more. Opening an old chat, a quick answer and a slash command change nothing but the list.

With no chats the panel is dark but for a line at the bottom, which names any machine that is out of reach. Clicking the panel clears finished and failed chats.

The typeface is Bahnschrift, which ships with Windows, drawn at the panel's own 960 x 640.

## How it is driven

- A native Windows program, no browser. It finds the panel by its hardware id (`DRS2555`), covers it, and checks once a second that it still does. Other windows that open there are moved to the main screen.
- `deskface.exe` is a watchdog that starts at sign-in and restarts the face when it crashes or freezes.
- Sessions come from the status files Claude Code keeps in `~/.claude/sessions`. No hooks or Claude settings are involved. These files are undocumented, so a Claude Code update could change them; `claude agents --json` is the documented view of the same fields.
- Other machines, one ssh host name a line in `%LOCALAPPDATA%\deskface\hosts.txt`, are read over ssh by `src/watch.py`, which runs from memory. Nothing is installed there. It sends session id, folder, chat title, status and how the last turn ended, never prompts or replies.

## Use

    .\install.ps1            build, install to %LOCALAPPDATA%\deskface, start now and at sign-in
    .\install.ps1 -Remove    take it out again

Needs the .NET 10 SDK to build and nothing to run. The log is `%LOCALAPPDATA%\deskface\deskface.log`.
`deskface.exe --shots folder` draws every screen to a file. Reinstall or sign in again after changing `hosts.txt`.
