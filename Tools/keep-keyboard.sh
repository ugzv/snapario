#!/bin/zsh
# keep-keyboard.sh <command…>: runs a test copy of the app, and ends it at once if it takes the
# keyboard or comes to the front, over whoever is working on this Mac. The app's checks do
# neither (`SelfCheck.leaveTheKeyboard`). This is for the way in that nobody has thought of.
#
# macOS writes to its log which app has the keyboard. Listening starts before the app does.
coproc /usr/bin/log stream --style compact --predicate 'process == "WindowServer" AND eventMessage CONTAINS "Updating policy"' 2>/dev/null
LISTENER=$!
trap 'kill $LISTENER $APP 2>/dev/null' EXIT INT TERM
read -t 10 -p line || { echo "FAIL  can't listen for the keyboard, so nothing was run."; exit 1 }
"$@" &
APP=$!
while kill -0 $APP 2>/dev/null; do
    read -t 0.3 -p line || continue
    [[ "$line" == *Process:*\(* || "$line" == *"key thief updated "*\(* ]] || continue
    NAME=$(lsappinfo find pid=$APP | grep -o '0x[0-9a-f]*-0x[0-9a-f]*')
    [[ -n "$NAME" && "$line" == *"$NAME ("* ]] || continue
    kill -9 $APP
    echo "FAIL  the test took the keyboard, over whatever you were doing. It was stopped."
    exit 1
done
wait $APP
