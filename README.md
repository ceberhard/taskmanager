# Task Organizer

A personal, single-user task organizer that runs on localhost. ASP.NET Core Razor Pages (.NET 10) with a SQLite database.

## Run

The app runs in the background, started at every logon with no window, from a published copy in `%LOCALAPPDATA%\TaskOrganizer\app`, at http://localhost:5142.

- **Set up or update it:** from Windows, `powershell -ExecutionPolicy Bypass -File tools\Publish-LocalApp.ps1` (from WSL: `powershell.exe -ExecutionPolicy Bypass -File "$(wslpath -w tools/Publish-LocalApp.ps1)"`). It stops the background copy, publishes the repository's current code, registers the "TaskOrganizer app" logon task and starts it. Run it again whenever new code should go live.
- **Its own window:** open http://localhost:5142 in Edge and choose "Install Task Organizer" (the install icon in the address bar, or ... > Apps > Install this site as an app). Pin it to the taskbar; Win+&lt;its position&gt; then jumps straight to it.
- **Your data** lives in `%LOCALAPPDATA%\TaskOrganizer`: the database `taskorganizer.db`, its `backups` (taken automatically before every schema change), the encrypted tokens, the local key and the Slack log. Publishing never touches it.
- **`dotnet run`** from the repository uses the same database. It cannot start while the background copy holds port 5142; to try changes, run it on another port against a scratch database:

```
dotnet.exe run --project src/TaskOrganizer.Web -- --urls=http://localhost:5199 --Database:Path=C:\Temp\scratch.db
```

## Build and test

```
dotnet.exe build
dotnet.exe test
```

`dotnet.exe test` runs two projects:

- `tests/TaskOrganizer.Tests` – fast tests of the rules and pages, no browser. Run it alone with `dotnet.exe test tests/TaskOrganizer.Tests`.
- `tests/TaskOrganizer.BrowserTests` – Playwright tests that start the real app on a free local port and drive it in a real browser (about 20 seconds). They use the Edge already installed on this machine, so there is nothing to download.
  - Use Chrome instead: set `TASKORGANIZER_BROWSER_CHANNEL=chrome`.
  - Watch them run: set `TASKORGANIZER_BROWSER_HEADED=1`.
  - Each test gets its own empty database and a fixed clock (19 November 2026, 10:00), so they never touch real data.

## Using it

- **Lanes.** Every open task sits in one lane:
  - **Inbox**: new arrivals waiting to be sorted (quick-add, interruptions, Jira, pull requests and Slack captures all land here).
  - **Focus**: what you are working on now. Starting a task moves it here, and it is the only lane where a task can be In progress. Unfinished Focus work simply stays in Focus; nothing "carries over". A badge warns when Focus gets big: 1 to 4 tasks OK, 5 to 8 Getting full, 9 or more Too many.
  - **On deck**: next up. Up to 3 tasks can be pinned to come first ("Pin next"); the rest follow by priority and expected date.
  - **Backlog**: everything else.
  - Each task row has one-click buttons to move it to the other lanes. Moving work in progress out of Focus sets it back to To do. Every move is kept in the task's history.
- **Interruption** (beside Add, or `Alt+I`) uses whatever is typed in the quick-add fields; with nothing typed it logs "Interruption at HH:mm". It lands in the Inbox, or Focus with "focus" ticked.
- **Quick-add** is at the top of every page. Press `/` to jump to it, type a title, press Enter. Project, priority, expected delivery date and size in hours are optional. New tasks land in the Inbox; tick "focus" to put one straight into Focus. Paste a Slack message link into the title to make it a Slack task linked to that message (the rest of the text is the title). If it is rejected, the reason appears under the box and what you typed is kept.
- **Task states.** A task is To do, In progress, On hold, Done for today, Done or Dropped.
  - **In progress** rows are blue with a badge. Today shows how many are in progress at once: 1 to 3 OK, 4 to 5 Warning, 6 to 7 Too many, 8 or more Danger.
  - **On hold** parks a task with a reason in your own words (under "Edit, hold, more" on any task), with an optional check-back date. It is left out of Focus hours and suggestions, and is listed under "On hold" on Today unless it sits in the Backlog. When the check-back day arrives it appears under "Follow up" at the top of Today and of Suggest tasks. Saved reasons are offered as you type and are managed in Settings.
  - **Done for today** (the main button on Today) keeps the task on show in green. From the next day it appears under "Finished earlier, confirm" with four choices: Done, Back to Focus, On deck, or Backlog. Signing it off dates the completion to when you marked it.
  - **Done** closes a task as finished. **Drop** closes it without doing it; only Done counts as delivered work. Both can be reversed from "Closed in the last 14 days" on the Backlog.
  - **Delete** (under "Edit, hold, more", after ticking the confirmation) removes a task and its history for good. It is for tasks created by mistake.
  - **History** (same place) lists every status change with its reason, and every change of size, priority and lane (and of planned day, from before lanes).
- **Today** starts with a time section (start, stop, log or correct today's time), then the review sections (finished earlier, follow up), the Inbox to sort, Focus with its hours against your daily target, done for today, on hold, On deck (folded away, with its count and how many are pinned showing), and what was done today. Focus hours count a task with no size at the assumed size, the same as a suggested day does.
- **Suggest tasks** (button on Today) fills Focus in three steps: tick today's focus projects and set the hours available, read the proposal and the reason given for each task, then untick or swap in tasks and press "Move these into Focus". Nothing moves until that button is pressed. Tasks already in Focus count toward the hours. Suggestions come from On deck and the Backlog; the Inbox is left for you to sort. The rules, in order:
  - Always included, most pressing first: Critical, overdue, due today, pinned next on deck. If these alone go past the hours available, nothing else is proposed and the ones that do not fit are marked.
  - One Low task when it fits, picked at random each day and unchanged for the rest of that day.
  - Very High tasks, from any project.
  - The rest of the day is split between focus projects and everything else (70/30 by default), best first; a task due within 3 working days ranks one priority level higher, and an On deck task comes before a Backlog task of the same rank.
  - A task with no size counts as 1 hour and is marked "assumed".
  - Focus share, assumed size and the due-soon window are in Settings.
  - Step 3 lists the left-out tasks by project, focus projects first, with a title filter.
  - Accepting a proposal records the day's hours available and focus projects. Today then measures against those hours, and asking for another suggestion the same day starts from the same choices.
- **Backlog** lists open tasks by project, with a count of open tasks at each priority.
  - Filter by project and priority; the filter is part of the address, so a view can be bookmarked.
  - Collapse or expand projects; the browser remembers which are collapsed.
  - Filter by status as well (To do, In progress, On hold, Done for today), and by lane.
  - In edit mode each project has a "Set for all" control that fills priority and/or date into every row of that project; adjust rows, then Save.
  - "Edit priorities, dates and hours" turns every row into inputs with one Save. Ctrl+Up / Ctrl+Down moves down a column. If any row is invalid, nothing is saved.
- **Appearance.** The Appearance button at the right of the menu bar picks a theme, an accent colour and compact rows. Themes come in three groups: everyday (Classic, Fluent light and dark, Clean, High contrast, Sepia paper, and "Match Windows", which follows the Windows light or dark setting), developer favourites (Solarized light and dark, Nord, Dracula, GitHub light and dark) and just for fun (Cyberpunk, Synthwave, Vaporwave, Gothic, Steampunk, Retro, Terminal, Matrix, Amber terminal, Blueprint, Neo-brutalist, Holiday). The accent colour replaces the theme's main colour for buttons, links, headings and in-progress work, and "Theme default" hands it back. Compact uses smaller text and buttons and puts each task's details on its title line, so more tasks fit on screen. All three are remembered by each browser, including the installed app. Themes live in `wwwroot/css/themes.css` and are listed in `Pages/Themes.cs`; the colours the app sets itself are variables at the top of `site.css`.
- While the clock is running, the time figures on every page update once a minute without reloading.
- **Time entries** can be flagged as Work (the default), PTO, Holiday or Sick with the picker on each entry; non-work entries are coloured, count toward the daily and weekly totals, and are listed under the weekly total. Entries may overlap (odd hours, or working on a day off); each counts in full. Only one entry can be running at a time.
- **Time** is the weekly clock-in/out log with the weekly goal, remaining hours and rollover balance.
- **Settings** holds the daily target, weekly goal, opening rollover balance, projects, and the imports from `refs/Time_Log.xlsx`: the "Daily Punchdown" task list and the start/end times on the "Overall" sheet. The time import skips and lists rows with no end time and rows in the undated weekend block, and offers the sheet's Rollover figure as your opening balance.

## Integrations

All three only read from the outside service; nothing is ever changed in Jira, Azure DevOps or Slack.

- **Jira, pull requests and Slack links.** Type one or more Jira keys or pull request numbers (or paste their links, or Slack message links) in the "Jira key, PR number or Slack link" box under quick-add, on any page. New tasks land in the Inbox; tick "focus" to put them (and existing ones that can still be worked on) into Focus. A Slack link gets a title such as `Slack message in #C0123ABCD` to rename, since the app cannot read Slack; it shares the Slack capture's key, so the hourly capture never adds the same message again.
  - A Jira ticket becomes `ROC-4698: <summary>` with the ticket's due date, filed under the project its prefix is mapped to (Settings, "Ticket prefix to project"; unmapped goes to Unfiled).
  - A pull request becomes `PR 26512 - <author first name> - <title>`, 0.5 h, High, under the project chosen in Settings.
  - The same ticket or pull request is never added twice; each task links back to it.
  - Set-up, in Settings under Integrations: the Jira site address (https://yourcompany.atlassian.net), your Jira email and an API token from id.atlassian.com (Security, API tokens); the Azure DevOps organisation address (https://dev.azure.com/yourorganisation) and a personal access token with the Code (Read) scope only. "Test connection" checks each.
  - Tokens are encrypted for your Windows user and stored in `%LOCALAPPDATA%\TaskOrganizer\credentials.json`, never in the database or the repository, and never shown again.
- **Slack.** React to a message with :mag_right: and run `/slack-capture` in Claude Code from this repository. Each reacted message becomes one task linked to the message. Run interactively, it also suggests requests from recent DMs and mentions for you to pick from. It also runs by itself every hour from 04:00 to 18:00 on weekdays, on Haiku (Windows Task Scheduler, "TaskOrganizer Slack capture"), logging to `%LOCALAPPDATA%\TaskOrganizer\slack-capture.log`. See `.claude/skills/slack-capture/SKILL.md`.
  - The skill adds tasks through `POST /api/external-tasks` on the running app, using the key the app writes to `%LOCALAPPDATA%\TaskOrganizer\local-api-key.txt` at startup. Web pages cannot call it.

## Changing the schema

Never delete the database to get a change through. Add a migration (command below). On start, if a migration is pending, the app first copies the database to the `backups` folder beside it and keeps the newest 10 copies.

```
dotnet.exe dotnet-ef migrations add <Name> --project src/TaskOrganizer.Web -o Data/Migrations
```

## Layout

- `src/TaskOrganizer.Web/Domain` – entities and enums
- `src/TaskOrganizer.Web/Services` – all business rules; the pages only call these, so an API can be added over the same services later
- `src/TaskOrganizer.Web/Pages` – Razor Pages
- `tests/TaskOrganizer.BrowserTests` – end-to-end browser tests (Playwright for .NET); reuses the app host from `tests/TaskOrganizer.Tests`
- `tests/TaskOrganizer.Tests` – tests for the services, run against an in-memory SQLite database built by the real migrations, plus page tests (`PageTests.cs`) that start the real app against a throwaway database file

## Notes

- `nuget.config` restricts restores to nuget.org so they do not depend on private feeds.
- `.gitignore` excludes the database and `refs/`, which contain real work data.
- When checking the app by hand from WSL, stop it by its Windows process ID (`taskkill.exe /PID <id> /F`). Stopping the WSL wrapper leaves the Windows process running and locks the build output.
