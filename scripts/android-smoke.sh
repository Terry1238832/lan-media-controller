#!/usr/bin/env bash
set -euo pipefail
mkdir -p checks
trap 'adb logcat -d -b crash > checks/crash.txt' EXIT
pkg=com.local.lanmediacontroller
adb install android/app/build/outputs/apk/debug/app-debug.apk
adb shell am start -W -n "$pkg/.MainActivity"
sleep 3
adb exec-out screencap -p > checks/phone.png
adb shell uiautomator dump /sdcard/isle.xml
adb pull /sdcard/isle.xml checks/before.xml
read -r x y < <(python3 - <<'PY'
import xml.etree.ElementTree as ET, re
btn = ET.parse('checks/before.xml').find(".//node[@content-desc='播放']")
x1,y1,x2,y2 = map(int, re.findall(r'\d+', btn.attrib['bounds']))
print((x1+x2)//2,(y1+y2)//2)
PY
)
adb shell input tap "$x" "$y"
uid=$(adb shell cmd package list packages -U "$pkg" | tr -d '\r' | awk -F'uid:' '{print $2}')
test -n "$uid"
assert_audio() {
    local name=$1
    for i in {1..8}; do
        adb shell dumpsys audio > "checks/$name-audio.txt"
        if grep -E "AudioPlaybackConfiguration .*u(id)?/pid:$uid/.*state:started" "checks/$name-audio.txt"; then return; fi
        sleep 1
    done
    grep -iE "PlaybackConfiguration|uid/pid|state:started" "checks/$name-audio.txt" | head -n 15
    return 1
}
# UIAutomator requires an idle window. While playing, use the audio service
# to verify the app's actual output instead of waiting for a static timeline.
sleep 3
adb exec-out screencap -p > checks/playing.png
assert_audio playing
adb shell settings put system accelerometer_rotation 0
adb shell settings put system user_rotation 1
sleep 3
adb exec-out screencap -p > checks/wide.png
assert_audio wide
