# Commsphere - FFXIV Roleplay Profiles

An FFXIV roleplay profile plugin for Dalamud: TRP3-style RP profiles, items and quests, styled after Final Fantasy X's menus. Inspired by Total RP 3 (not affiliated). A Dalamud plugin plus a small server (Cloudflare Worker + D1) that it talks to.

## Features
- Profiles: about, at a glance, personality, preferences, pets
- FFX-style party hub and full-screen character info, with Equipment and Inventory
- In Character status, Looking for RP, conditions (auras)
- Profiles on your target, names over heads, RP names in chat
- Items, letters and quests you make yourself; gifts, trades, stashes in the world, team banks
- Dice in chat (`/roll 1d20+5`, or `/roll Agility` for a stat on your profile), scenes, an RP map, a board, teams and events, thank-you notes
- Tonight: who's looking for RP, open scenes, events and matches on your data centre
- Memory spheres: leave a moment in the world for others to find, play and answer
- Scene memories: a Journal page for everyone who was there, once a scene ends
- Bonds on both characters' profiles, once both agree
- RP battles: turn-based, FFX-style, against NPCs or other players. Your job sets what each move does; the name, look and category are yours. Off until you turn them on in Settings > Battles
- Blitzball teams: positions, matches, a hand-kept scoreboard, records

## Install (players)
1. In game, `/xlsettings` > Experimental > Custom Plugin Repositories, add
   `https://raw.githubusercontent.com/projectsynofficial-hub/Commsphere---FFXIV-Roleplay-Profiles/main/repo.json`, press +, Save and Close.
2. `/xlplugins` > All Plugins > search "Commsphere" > Install.
3. Open it with `/sphere` and link your character. Everyone joins the same Commsphere network by default (a different server can be set in Config).

## Run a server
See `SETUP.txt`. Copy `server/wrangler.example.toml` to `server/wrangler.toml` and put in your own database id.

## Build
`build.bat` (needs the .NET 10 SDK and XIVLauncher run at least once).

Unofficial fan project by SYN.exe. Final Fantasy X and Final Fantasy XIV belong to Square Enix. Not affiliated with or endorsed by them.

# NEW! RP Combat (WIP)
Proof of Concept: https://www.youtube.com/watch?v=-glt-QBV244
