#!/bin/sh
# The Render image's two processes (deploy/render/Dockerfile): the readings simulator in the background, restarted a
# minute after it stops, when the devices file the seed wrote is there (a Render secret file); then the API, in this
# process's place, so Render's stop signal reaches it.
if [ -f "$Demo__DevicesPath" ]; then
    (
        cd /app/demo || exit 1
        while true; do
            dotnet Solaris.Demo.dll simulate
            echo "[start.sh] The simulator stopped (exit $?); starting it again in 60 s."
            sleep 60
        done
    ) &
else
    echo "[start.sh] No devices file at $Demo__DevicesPath: the simulator isn't started (seed, then add the file)."
fi

cd /app/api || exit 1
exec dotnet WebAPI.dll
