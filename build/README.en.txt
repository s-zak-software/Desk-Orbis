Desk-Orbis
==========

A circular desktop launcher that opens with a hotkey.
Launch apps, files, folders and URLs quickly from two rings that spread out from the center.


- Requirements
  Windows 10 / 11 (64-bit)
  No other software is required.


- Getting started
  1. Run Desk-Orbis-<version>-setup.exe to install it.
     * Administrator rights are not required (it is installed in %LOCALAPPDATA%\Programs\Desk-Orbis).
     * The language you choose at the start of the setup becomes the app's language.
     * You can choose "Start Desk-Orbis when Windows starts".
  2. Desk-Orbis stays in the notification area (bottom right of the taskbar).
  3. Press Alt + Space to open the menu.
     The first time, "Welcome to Desk-Orbis" explains the basics
     (you can open it any time: right-click the notification area icon -> "How to use...").
     Clicking the Desk-Orbis icon pinned to Start or the taskbar,
     or the notification area icon, also opens the menu.

  * If "Windows protected your PC" appears, choose "More info" -> "Run anyway"
    (it appears because this is an unsigned app by an individual developer).
  * To update, just install the new version over the old one (your settings are kept).


- Basic use
  Mouse
    * Hover over (or click) a category ... shows its items on the outer ring
    * Click an item ... launch it
    * Right-click ... add, edit or delete on the spot
    * Drag ... move items and categories (press and move a little to start)
        Drop on another item       ... move to that item's place
                                     (while dragging, the other items make room to show where it goes)
        Drop on the center of a group / on a category ... move into it
        Drag a category to another direction ... swap directions
        Press Esc to cancel.
    * Mouse wheel ... rotate the outer ring (when there are many items)
    * Click the center ... back to home (at home: search / recently used)
    * List beside the ring ... shows the items of the current ring vertically; you can also click a row

  Keyboard
    * Arrow keys ... select the category / item in that direction
        Same direction you came from ... go to the next ring
        At a right angle             ... rotate the ring to the neighbor
        Opposite direction           ... go back one step
        (At a right angle, Down and Right go to the next item in the list, Up and Left to the previous one)
    * Enter ... launch (at home: open recently used)
    * Esc   ... go back one step (at home: close)
    * F2    ... rename (items, groups, categories; for file items and folder contents,
               you can also rename the actual file)
    * Ctrl+1-9 ... pick the item at one of the 8 visible positions, laid out like the numeric keypad
               (8 up, 6 right, 2 down, 4 left, 9 7 3 1 diagonals, 5 the center). The number keys
               above the letters work the same. While you hold Ctrl, each position shows its number.
    The hints below the list also show what each key does.


- Search and recently used
  * Just start typing after opening the menu to search by name, path or category.
  * Apps that are not registered can also be found if they are in the Start menu
    (shown as "Start menu apps"). Right-click -> "Add to ring..." to add one to a ring.
    You can turn this off in Settings -> General.
    Case and full-width / half-width characters are ignored.
    Separate words with spaces to find items that contain all of them.
  * With nothing typed, "Recently used" items are listed, newest first.
    Alt+Space -> Enter -> Enter launches the item you used last again.
  * Up/Down to select, Enter to launch, Esc to go back.
  * Recording history, showing "Recently used" (keep recording but hide the list),
    and clearing the history are in Settings -> General.
    Only items launched from Desk-Orbis are recorded, on your PC only (browser history is never read).


- Groups, links and favorites
  * You can create "groups" (folder-like collections) inside a category,
    and groups inside groups (up to 3 levels).
    Example: "Work" category > "Daily" group > report tool, mail, timesheet
    When you select a group (hover / click / Enter / the direction you came from),
    the rings shift one level inward: the current level on the inside, the group's contents outside.
    Use the opposite direction or Esc to go back one level. Click the breadcrumb at the top
    (Home > Work > Daily) to jump to that level, or click the center to go home.
  * Launch all: Shift+click a group (Shift+Enter with the keyboard), or
    right-click -> "Launch all", to launch every item directly inside the group at once
    (groups inside it and disabled items are skipped).
  * Folder contents: hover over a "folder" item (or move into it with the arrow key)
    to show the files and folders inside on the ring, so you can browse without opening Explorer
    (up to 100, newest first). Click / Enter opens it in File Explorer.
    You can turn this off in Settings -> General.
  * A registered item can be placed in other categories or groups as a "link".
    Editing the original updates all of its links.
  * Favorites: create a "Favorites" category and collect frequently used items with
    right-click -> "Link to another location...".
  * Create them by right-clicking in the menu, or with "Add group" / "Add link" in Settings.


- Settings
  Right-click the notification area icon -> "Settings..."
  * Add, edit and reorder items (you can also drag and drop files to register them)
  * Category names and icons (8 directions)
  * Border colors of items, groups and categories (pick from the color swatches in the edit window,
    e.g. right-click in the menu -> "Edit...")
  * Language, hotkey, animation, start with Windows (General tab)
  * Appearance (Appearance tab): color theme (dark / light / follow Windows),
    disc (background) color and opacity, menu size, the list beside the ring and keyboard hints (on / off),
    twinkling stars (on / off),
    launch effect (none / sparkle / supernova / shooting star / random)
  * Sound (Sound tab): sound effect style (6 space-themed styles),
    when to play (opening / rotating / launching), volume

  * Moving settings (General tab): export your settings to a file and
    import them on another PC. Importing replaces your current settings,
    which are backed up automatically first. Launch history and start-with-Windows are not included.

  Settings file: %APPDATA%\Desk-Orbis\settings.json
  Settings are backed up automatically once a day (last 14 days; restore with Settings -> General -> "Restore from backup...").

- Language
  Japanese, English, Simplified Chinese, Traditional Chinese, Korean, German, French,
  Spanish, Portuguese (Brazil) and Vietnamese.
  Change it in Settings -> General -> "Language" (Desk-Orbis restarts to switch).
  "Auto" uses the language chosen during setup (or the Windows display language).

- Checking for new versions
  Once a day, Desk-Orbis asks GitHub (s-zak-software/Desk-Orbis) for the latest version number
  and notifies you if a new version is available (no usage information is sent).
  If it cannot connect, it tries again later.
  Right-click the notification area icon -> "Download new version ..." to open the download page.
  You can turn this off or check now in Settings -> General -> "Updates".

- Item sets (for work, for home, ...)
  Right-click the notification area icon -> "Item sets"
  * Create several sets of categories and items and switch between them
    (hotkey, appearance, sound and other settings are shared by all sets).
  * Create a new set by duplicating the current set, duplicating only its categories, or starting empty.
  * Rename and delete sets here too. You cannot switch while Settings is open.

- Uninstall
  Uninstall Desk-Orbis from Windows Settings -> Apps -> Installed apps.
  * A running Desk-Orbis is closed automatically.
  * The start-with-Windows registration is removed.
  * At the end you are asked whether to delete your settings (registered items and categories) too.

- Supporting development
  Desk-Orbis is free to use. Your support for its development is a great encouragement.
  Right-click the notification area icon -> "Support development..." (or the button at the bottom left of Settings).
  All features are available whether or not you support it (supporting does not unlock features or come with rewards).
  * From Japan: OFUSE  https://ofuse.me/c3ac3f49
  * From outside Japan: Ko-fi  https://ko-fi.com/szaksoftware

- License
  Copyright (c) 2026 s.zak.software. All rights reserved.
  Free to use. Redistribution and modification are not permitted. See LICENSE.txt in the same folder,
  and THIRD-PARTY-NOTICES.txt for the included third-party software (.NET).
  https://github.com/s-zak-software/Desk-Orbis
