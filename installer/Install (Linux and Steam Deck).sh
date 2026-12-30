#!/bin/bash
# Installs the mods and their loader into Battleheart Legacy, or removes them again with "--remove".
# BHL_GAME can name the game folder if it isn't found by itself.
here=$(dirname "$(realpath "$0")"); files=$here/Files

# Started with a double click there is no window to read in, so the last word goes into a message box.
end() {
    echo; echo "$2"
    if [ ! -t 1 ]; then
        kdialog --title "Battleheart Legacy Mods" $([ "$1" = 0 ] && echo --msgbox || echo --error) "$2" 2>/dev/null ||
            zenity $([ "$1" = 0 ] && echo --info || echo --error) --title "Battleheart Legacy Mods" --no-markup --text "$2" 2>/dev/null
    fi
    exit "$1"
}

# Steam writes down all its library folders in one file.
find_game() {
    [ -n "$BHL_GAME" ] && { echo "$BHL_GAME"; return; }
    local steam library
    for steam in "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/snap/steam/common/.local/share/Steam"; do
        [ -f "$steam/steamapps/libraryfolders.vdf" ] || continue
        while IFS= read -r library; do
            [ -f "$library/steamapps/common/Battleheart Legacy/BHLegacy.exe" ] && { echo "$library/steamapps/common/Battleheart Legacy"; return; }
        done < <(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$steam/steamapps/libraryfolders.vdf")
    done
}

game=$(find_game)
[ -f "$game/BHLegacy.exe" ] || end 1 "Battleheart Legacy wasn't found. Install it in Steam first."
echo "Game: $game"
# Wine shows programs with their Windows path, so this doesn't find an editor or a script with the name in it.
pgrep -f '^([A-Za-z]:.*)?BHLegacy\.exe' >/dev/null && end 1 "Please quit the game first."

registry=$(realpath -m "$game/../../compatdata/1122490/pfx/user.reg")
section='[Software\\Wine\\AppDefaults\\BHLegacy.exe\\DllOverrides]'

# Proton keeps the registry in memory and writes it to the disk when it ends, a moment after the game.
closed() {
    local try pid running
    for try in $(seq 30); do
        running=
        for pid in $(pgrep '^wineserver'); do tr '\0' '\n' < "/proc/$pid/environ" 2>/dev/null | grep -q '^WINEPREFIX=.*/compatdata/1122490/' && running=1; done
        [ -z "$running" ] && return
        sleep .5
    done
    end 1 "The game is still closing. Please run this again in a minute."
}

if [ "$1" = --remove ]; then
    for file in "$files"/BepInEx/plugins/*.dll; do rm -f "$game/BepInEx/plugins/$(basename "$file")" "$game/BepInEx/plugins/$(basename "$file").off"; done
    others=$(find "$game/BepInEx/plugins" "$game/BepInEx/patchers" \( -name '*.dll' -o -name '*.off' \) 2>/dev/null)
    [ -n "$others" ] && end 0 "The mods are removed. The loader stays, because there are other mods: $others"
    rm -rf "$game/BepInEx"
    rm -f "$game/winhttp.dll" "$game/doorstop_config.ini" "$game/.doorstop_version"
    if [ -f "$registry" ]; then
        closed; sed -i '/^\[Software\\\\Wine\\\\AppDefaults\\\\BHLegacy\.exe\\\\DllOverrides\]/,/^$/d' "$registry" && [ -s "$registry" ] && rm -f "$registry.before-mods"
    fi
    end 0 "The mods and their loader are removed."
fi

[ -d "$files" ] || end 1 "The folder \"Files\" is missing. Unpack the whole zip first."
# A loader that is already there keeps its version and settings.
if [ ! -f "$game/BepInEx/core/BepInEx.dll" ] || [ ! -f "$game/winhttp.dll" ]; then
    cp -r "$files/." "$game/" || end 1 "The files couldn't be copied. Is the disk full?"
fi
mkdir -p "$game/BepInEx/plugins"
for file in "$files"/BepInEx/plugins/*.dll; do
    # Mods that were turned off in the mod manager stay off.
    name=$(basename "$file"); [ -f "$game/BepInEx/plugins/$name.off" ] && name=$name.off
    cp "$file" "$game/BepInEx/plugins/$name" || end 1 "The mods couldn't be copied. Is the disk full?"
done

# Proton has to be told to use the loader. That entry is for this game alone and lies beside its saves, so a copy is made first.
if [ ! -f "$registry" ]; then
    end 0 "The mods are installed. One thing is left: start the game once, quit it, and run this again."
elif ! grep -qF "$section" "$registry"; then
    closed
    cp -p "$registry" "$registry.before-mods" && printf '\n%s\n"winhttp"="native,builtin"\n' "$section" >> "$registry" || end 1 "The game's Proton settings couldn't be changed."
fi
end 0 "The mods are installed. Start the game as usual, and click the puzzle piece on the map to see them."
