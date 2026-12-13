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
sleep 3
adb shell uiautomator dump /sdcard/isle.xml
adb pull /sdcard/isle.xml checks/playing.xml
grep -q 'content-desc="暂停"' checks/playing.xml
adb shell settings put system accelerometer_rotation 0
adb shell settings put system user_rotation 1
sleep 2
adb exec-out screencap -p > checks/wide.png
adb shell uiautomator dump /sdcard/isle.xml
adb pull /sdcard/isle.xml checks/wide.xml
grep -q 'content-desc="暂停"' checks/wide.xml
