#!/bin/sh
# Runs a command inside a private virtual desktop. Needs xvfb, openbox, picom, dbus-x11 and xdotool; the window check also xterm and gedit.
exec dbus-run-session -- xvfb-run -a -s "-screen 0 1280x800x24" sh -c 'export GTK_A11Y=atspi NO_AT_BRIDGE=0; unset WAYLAND_DISPLAY; (/usr/libexec/at-spi-bus-launcher --launch-immediately >/dev/null 2>&1 &); openbox >/dev/null 2>&1 & sleep 1; picom --backend xrender >/dev/null 2>&1 & sleep 1; "$@"' sh "$@"
