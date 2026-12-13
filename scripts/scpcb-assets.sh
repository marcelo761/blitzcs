#!/bin/bash
set -eu
source_dir=$1
dest=$2
mkdir -p "$dest/Saves" "$dest/Map Creator"
for item in GFX SFX Data Loadingscreens Credits.txt ReadMe.txt Changelog.txt fmod.dll zlibwapi.dll; do
    cp -a "$source_dir/$item" "$dest/"
done
cp -a "$source_dir/Map Creator/Maps" "$dest/Map Creator/"
sed -e 's/^launcher enabled = .*/launcher enabled = false/' -e 's/^play startup video = .*/play startup video = false/' -e 's/^gfx driver = .*/gfx driver = 1/' -e 's/^check for updates = .*/check for updates = false/' -e 's/^fullscreen = .*/fullscreen = false/' -e 's/^borderless windowed = .*/borderless windowed = false/' "$source_dir/options.ini" > "$dest/options.ini"
