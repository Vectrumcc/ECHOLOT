#!/bin/bash
# Builds the app for Android phones and tablets:  apps/godot/scripts/android.sh [debug|release]
# Result: apps/godot/build/echolot.apk. Works from a fresh clone. Needs Java 17 or newer, the Android SDK (platform-tools and
# build-tools, found through ANDROID_HOME) and the export templates of Godot; says what is missing.
# debug    signed with the debug key of Godot, which is made if there is none. The engine runs slower than in a release.
# release  signed with your own key, from GODOT_ANDROID_KEYSTORE_RELEASE_PATH, GODOT_ANDROID_KEYSTORE_RELEASE_USER (name of the
#          key in it) and GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD.
# Paths of keys are meant from where the script is called.
for name in GODOT_ANDROID_KEYSTORE_DEBUG_PATH GODOT_ANDROID_KEYSTORE_RELEASE_PATH; do
  [ -z "${!name}" ] || export "$name=$(realpath -m "${!name}")"
done
cd "$(dirname "$0")/.." || exit 1
kind=${1:-debug}; version=4.8.stable.mono
[ "$kind" = debug ] || [ "$kind" = release ] || { echo "usage: android.sh [debug|release]"; exit 1; }
missing=()
need() { missing+=("$1"); }

# ---------- Is everything there? ----------

command -v node > /dev/null || need "node: Node.js 22 or newer"
command -v dotnet > /dev/null || need "dotnet: the .NET SDK 10 (on Ubuntu: scripts/setup-ubuntu.sh)"
if ! command -v godot > /dev/null; then need "godot: Godot 4.8 with C# (on Ubuntu: scripts/setup-ubuntu.sh)"
elif [[ $(godot --headless --version 2> /dev/null | tail -1) != $version* ]]; then need "godot: version $version, found $(godot --headless --version 2> /dev/null | tail -1)"; fi

if [ -z "$JAVA_HOME" ] && command -v javac > /dev/null; then JAVA_HOME=$(dirname "$(dirname "$(realpath "$(command -v javac)")")"); fi
java=0; [ -z "$JAVA_HOME" ] || java=$("$JAVA_HOME/bin/java" -version 2>&1 | grep -oE '"[0-9]+' | tr -d '"' | head -1)
if [ "${java:-0}" -lt 17 ] || [ ! -x "$JAVA_HOME/bin/javac" ] || [ ! -x "$JAVA_HOME/bin/keytool" ]; then need "Java 17 or newer, a whole JDK (JAVA_HOME; on Ubuntu: apt install openjdk-21-jdk-headless)"; fi

for sdk in "${ANDROID_HOME%/}" "$ANDROID_SDK_ROOT" /opt/android-sdk "$HOME/Android/Sdk"; do [ -n "$sdk" ] && [ -d "$sdk" ] && break; sdk=; done
tools=$(ls -d "$sdk"/build-tools/*/ 2> /dev/null | sort -V | tail -1)
if [ -z "$sdk" ]; then need "the Android SDK (ANDROID_HOME): https://developer.android.com/studio#command-line-tools-only"
else
  [ -x "$tools/apksigner" ] && [[ $(basename "$tools") =~ ^(3[5-9]|[4-9][0-9])\. ]] || need "build-tools of the Android SDK: sdkmanager 'build-tools;36.1.0'"
  [ -x "$sdk/platform-tools/adb" ] || need "platform-tools of the Android SDK: sdkmanager platform-tools"
fi

data=${XDG_DATA_HOME:-$HOME/.local/share}/godot
template=$data/export_templates/$version/android_$kind.apk
[ -s "$template" ] || need "$template: from Godot_v4.8-stable_mono_export_templates.tpz, see https://godotengine.org/download"

if [ "$kind" = release ]; then
  for name in PATH USER PASSWORD; do name=GODOT_ANDROID_KEYSTORE_RELEASE_$name; [ -n "${!name}" ] || need "$name, for the key that signs a release"; done
  key=$GODOT_ANDROID_KEYSTORE_RELEASE_PATH
  [ -z "$key" ] || [ -f "$key" ] || need "the keystore $key"
fi
if [ ${#missing[@]} -gt 0 ]; then echo "These are missing:"; printf '  %s\n' "${missing[@]}"; exit 1; fi

# ---------- The game ----------

scripts/prepare.sh || exit 1

# ---------- The app ----------

# Godot reads its settings and templates from a folder of its own, so that nothing the user has set up is changed or matters.
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
mkdir -p "$work/data/godot/export_templates/$version" "$work/config" "$work/cache" build
# Godot asks for four packages of the SDK in fixed versions, but without a Gradle build it only uses these two.
mkdir -p "$work"/sdk/{build-tools,platforms/android-36,cmdline-tools/latest}
ln -s "$sdk/platform-tools" "$work/sdk/platform-tools"; ln -s "${tools%/}" "$work/sdk/build-tools/36.1.0"
node scripts/android-template.mjs "$template" "$work/data/godot/export_templates/$version/android_$kind.apk" || exit 1
echo $version > "$work/data/godot/export_templates/$version/version.txt"

if [ "$kind" = debug ]; then
  # The same key every time, or Android refuses to replace the app on the phone.
  key=${GODOT_ANDROID_KEYSTORE_DEBUG_PATH:-$data/keystores/debug.keystore}
  export GODOT_ANDROID_KEYSTORE_DEBUG_PATH=$key
  export GODOT_ANDROID_KEYSTORE_DEBUG_USER=${GODOT_ANDROID_KEYSTORE_DEBUG_USER:-androiddebugkey}
  export GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD=${GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD:-android}
  if [ ! -f "$key" ]; then
    mkdir -p "$(dirname "$key")"
    "$JAVA_HOME/bin/keytool" -genkey -keystore "$key" -storepass "$GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD" -keypass "$GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD" \
      -alias "$GODOT_ANDROID_KEYSTORE_DEBUG_USER" -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=Android Debug,O=Android,C=US" > "$work/key" 2>&1 \
      || { echo "BAD   debug key"; cat "$work/key"; exit 1; }
    echo "ok    new debug key: $key"
  fi
fi

apk=$PWD/build/echolot.apk; start=$SECONDS
rm -f "$apk" "$apk.idsig"
export JAVA_HOME ANDROID_HOME=$work/sdk
# "EditorSettings not instantiated yet" in the output is harmless.
XDG_DATA_HOME=$work/data XDG_CONFIG_HOME=$work/config XDG_CACHE_HOME=$work/cache \
  godot --headless --path game "--export-$kind" Android "$apk" > "$work/export" 2>&1
code=$?
if [ $code != 0 ] || [ ! -s "$apk" ]; then
  rm -f "$apk"; mv "$work/export" build/android.log
  echo "BAD   export, exit code $code, log: $PWD/build/android.log"; grep -vE "^ADDING|^\[ *[0-9]+%" build/android.log | tail -30; exit 1
fi
echo "ok    export ($((SECONDS - start)) s)"
if godot --headless --path game --script res://import/phone/check.gd > "$work/pictures" 2>&1; then echo "ok    pictures for phones: $(grep -E "^[0-9]+ pictures" "$work/pictures")"
else rm -f "$apk"; echo "BAD   pictures for phones"; grep -E "^BAD|ERROR|^[0-9]+ pictures" "$work/pictures" | head -20; exit 1; fi

# ---------- Is it what it should be? ----------

bad=0
expect() { # what, expected, found
  if [ "$2" = "$3" ]; then echo "ok    $1: ${3//$'\n'/, }"; else bad=1; echo "BAD   $1: expected ${2//$'\n'/, }, found ${3//$'\n'/, }"; fi
}
"$tools/apksigner" verify --verbose --print-certs "$apk" > "$work/sign" 2>&1; expect "signature, exit code of apksigner" 0 $?
grep -E "^Verified using v[23] .*true|SHA-256 digest" "$work/sign" | sed 's/^/      /'
"$tools/aapt2" dump badging "$apk" > "$work/badging" 2>&1
expect package io.github.johannso.echolot "$(grep -oP "^package: name='\K[^']+" "$work/badging")"
expect processors "'arm64-v8a'" "$(grep -oP "^native-code: \K.*" "$work/badging")"
expect permissions $'android.permission.INTERNET\nandroid.permission.VIBRATE' "$("$tools/aapt2" dump permissions "$apk" | grep -oP "^uses-permission: name='\Kandroid[^']+" | sort)"
unzip -l "$apk" > "$work/files"
for file in lib/arm64-v8a/libgodot_android.so lib/arm64-v8a/libmonosgen-2.0.so assets/project.binary; do
  expect "$file" 1 "$(grep -c " $file$" "$work/files")"
done
# Phones with Android 15 and memory pages of 16 KB start only apps whose libraries are laid out for them, in the file and in themselves.
"$tools/zipalign" -c -P 16 4 "$apk" > "$work/align" 2>&1; expect "libraries at 16 KB in the APK, exit code of zipalign" 0 $?
expect "libraries not made for pages of 16 KB" "" "$(node scripts/android-pages.mjs "$apk")"
expect "assemblies of the game" 2 "$(grep -cE "/(Echolot|Echolot.Core)\.dll$" "$work/files")"
rm -f "$apk.idsig" # only for "adb install --incremental"
ls -lh "$apk"
exit $bad
