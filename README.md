# LandMark for Macro Deck

**Bookmark your clients. Land at zero every launch.** This plugin lets Macro Deck 3 switch [LandMark](https://github.com/JaredC01/LandMark) window layouts for EVE Online.

- **Plugin ID:** `io.github.jaredc01.landmark`
- **Publisher:** JaredC01
- **Version:** 0.2.1
- **Requires:** [LandMark](https://github.com/JaredC01/LandMark) 0.1.0 or later, on Windows.

## What it adds

**Actions**

| Action | Settings | Button state |
|---|---|---|
| Apply layout | Layout, chosen from a list read live from LandMark | Active / Inactive / Unavailable |
| Reapply current layout | None | Ready (label "Reapply layout", Macro Deck's normal look) / Unavailable |
| Cycle stacked clients | None | Ready (label "Cycle stack", Macro Deck's normal look) / Unavailable |
| Hide current stack | None | Hide stack / Hide client (green) / Nothing to hide (gray) / Unavailable |
| Pause or resume auto-placement | Toggle, Pause or Resume | On / Paused / Unavailable |
| Show or minimize all clients | Toggle, Minimize all or Restore all; for Toggle, Skip Show remaining | What a press will do: Show all / Show remaining / Hide all (Toggle), plus All shown / All hidden for the other modes, and Unavailable |
| Close clients | Characters to close, ticked from a list read live from LandMark | Close clients / Press again to close / Closing… / Not running / Unavailable |
| Switch layouts | Toggle between two (Layout A, Layout B), Cycle through ticked layouts, Next or Previous | Each layout green (active) or gray (not active, last used), and Unavailable; none for Next / Previous |

**Switch layouts** switches layouts from one button:

- **Toggle between two layouts:** a press switches between A and B. **Cycle through ticked layouts:** each press moves to the next ticked layout in LandMark's tab order, wrapping around. **Next / Previous layout:** steps through all layouts.
- **Toggle and Cycle buttons show where you are:** green with the active layout's full name and a dot per layout (⚫ is the active one, ⚪ the others), or "3 of 6" above 5 layouts.
- **They return to the last one used.** While another layout is active, the button is gray and shows the layout it last had active; a press brings it back. This is remembered across restarts, and buttons with exactly the same layouts share it.
- Several buttons can each switch their own pair, for example one per main character.
- The labels are set when the button first uses the states (⚡). After changing a button's layouts, or renaming one in LandMark, toggle ⚡ off and on to refresh them.

**Cycle stacked clients** does what LandMark's Cycle stacked clients hotkey does: it brings the next running client in a stack (characters sharing a spot in LandMark's layout) to the front and gives it focus. It acts on the stack of the EVE client you're in, or the stack under the mouse pointer, so it works best from a phone or tablet, where focus stays in EVE.

**Hide current stack** minimizes the running clients of one stack and leaves every other client alone (needs LandMark 0.5.0 or later):

- It acts on the stack of the EVE client you're in. If that client isn't stacked, it hides just that client. If focus isn't in EVE, it acts on the stack, or single client, under the mouse pointer.
- Clients set to **Ignored** for Show / minimize all are never hidden.
- The button shows what a press will hide: **Hide stack** or **Hide client** (green), or **Nothing to hide** (gray).
- There's no toggle. **Reapply layout** (with "Bring followed clients to the front when applying a layout" on) or **Show all** brings the clients back.

**Close clients** closes the characters ticked for that button, and always takes two presses:

- At rest the button is light red, so it stands out from Show / Hide buttons. The first press turns it strong red (**Press again to close**) for 5 seconds. Nothing is closed yet.
- A second press in that time closes the ticked characters that are running, and the button shows **Closing…** (amber) until they've gone. With no second press, it goes back to **Close clients**.
- Closing is the same as clicking each window's close button, never forced. If a client is still open after about 10 seconds, for example at EVE's quit prompt, LandMark says so.
- For "close everything", tick every character. A character LandMark sees for the first time later isn't included until you tick it.
- Buttons with exactly the same characters ticked arm together.

**Show or minimize all clients** works on every EVE client at once:

- **Minimize all** minimizes every client.
- **Restore all** restores minimized clients and brings every client to the front, including ones that were only behind other windows, without taking focus.
- **Toggle** does what the button shows: **Hide all** minimizes everything, and **Show all** or **Show remaining** restores and raises everything.
- **Button states** show what a press will do:
  - **Show all** (green): every client is minimized.
  - **Show remaining** (light green): some clients aren't showing.
  - **Hide all** (gray): every client is in front.
- **Skip Show remaining** (Toggle only, off by default) leaves out the middle step: the button shows **Hide all** while any client is in front, and **Show all** when none are. Useful when Windows groups the EVE clients under one taskbar button, so you can't minimize them one by one there.

  The Minimize all and Restore all modes are green until there's nothing left to do, then show **All hidden** or **All shown**.

Other EVE clients and click-through overlays don't count as covering a client.

To make a button light up for its layout, adopt the action as the button's state provider in the button editor. Macro Deck then follows LandMark: when another layout is applied, from the deck, the tray or the command line, the button updates within about a second.

**Variables**

| Variable | Type | Value |
|---|---|---|
| `landmark_active_layout` | Text | The current layout's name |
| `landmark_paused` | Boolean | Whether auto-placement is paused |
| `landmark_running` | Boolean | Whether LandMark is running |
| `landmark_clients` | Number | How many logged-in EVE clients LandMark sees |
| `landmark_clients_visible` | Number | How many clients are in front |
| `landmark_clients_minimized` | Number | How many clients are minimized |
| `landmark_clients_behind` | Number | How many clients are behind other windows |

For example, put `{{ vars.landmark_active_layout }}` in a button label to show the current layout.

If LandMark isn't running, actions fail with "LandMark isn't running", button states show Unavailable, and the variables read as not available, except `landmark_running`, which reads false.

## How it talks to LandMark

The plugin uses LandMark's private local connection, a named pipe that only programs running as the same Windows user can reach. It never sends keystrokes to EVE and never touches EVE's files.

## Build it

1. Install the **.NET 10 SDK** from https://dotnet.microsoft.com/download/dotnet/10.0 if you haven't already. It's the same one LandMark uses.
2. Install the Macro Deck CLI once with `dotnet tool install --global MacroDeck.Plugin.Cli --prerelease`.
3. Double-click **`build.bat`** to build, package and validate the plugin.
4. When it's done, the package is in the **`output`** folder (`io.github.jaredc01.landmark-<version>.macroDeckPlugin`), and Explorer opens with it selected.

The first build needs an internet connection to download the Macro Deck SDK and plugin tools.

## Test it

Make sure LandMark is running first.

**Option 1: run it straight from the project (quickest while testing).** With Macro Deck 3 open, run this from the project folder:

```
macrodeck-plugin run --project src/LandMark.MacroDeck
```

Approve the pairing prompt in Macro Deck. The plugin runs until you press Ctrl+C, and its log appears in the console. Opening `LandMark.MacroDeck.slnx` in Visual Studio or Rider and pressing F5 does the same.

**Option 2: install the package.** Install the `.macroDeckPlugin` file from Macro Deck's plugin settings. Macro Deck clearly marks it as not coming from the Store, which is expected for a test build.

A good first test:

1. Add **Apply layout** to two buttons, each with a different layout, and adopt each as its button's state provider.
2. Press each button and watch both the windows and the buttons change.
3. Apply a layout from LandMark's tray menu and check that the deck follows.
4. Close LandMark and check that the buttons show Unavailable.

## Before publishing to the Store

- **License.** `manifest.json` says `MIT`. Change it if you prefer another license.
- **Repository.** `manifest.json` points at `https://github.com/JaredC01/LandMark-Macro-Deck-Plugin`. Update it if the code lives elsewhere.
- **AI declaration.** `manifest.json` declares `generatedAssets: true`, because the icon was created with AI help. The plugin itself doesn't use AI while it runs.
- **Publishing.** Use the Macro Deck Creator Portal and the release workflow described in Macro Deck's developer docs. The Store reviews and signs the package.
- **Preview SDK.** Macro Deck 3 and its SDK are still in preview, so a future SDK release may need small updates here.

## Button styling

Every LandMark button uses the same default look:

- **Green:** the state is active, or pressing will do something.
- **Gray (#666666, white text):** inactive.
- **Light red (#fca5a5, dark red text):** Close clients at rest.
- **Red / amber:** Close clients is waiting for the second press / closing.
- **Slate (#4a5568):** LandMark isn't running.

Every state sets both a background and a text color, so buttons look the same in Macro Deck's light and dark themes.

Defaults only apply when a button first uses the states (the ⚡ on the action). To pick up new defaults on an existing button, turn the ⚡ off and on. Note that this resets that button's state styling.
