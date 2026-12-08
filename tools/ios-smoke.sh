#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [[ -z "${DOTNET_ROOT:-}" && -x "$HOME/.dotnet/dotnet" ]]; then
    export DOTNET_ROOT="$HOME/.dotnet"
fi
if [[ -n "${DOTNET_ROOT:-}" ]]; then export PATH="$DOTNET_ROOT:$PATH"; fi

DEVICE="${1:-}"
if [[ -z "$DEVICE" ]]; then
    DEVICE="$(xcrun simctl list devices available | awk -F '[()]' '$1 ~ /iPhone 17 Pro $/ { print $2; exit }')"
fi
if [[ -z "$DEVICE" ]]; then
    DEVICE="$(xcrun simctl list devices available | awk -F '[()]' '$1 ~ /iPhone / { print $2; exit }')"
fi
if [[ -z "$DEVICE" ]]; then
    echo "No available iPhone simulator was found." >&2
    exit 1
fi

OUTPUT="${IOS_SMOKE_OUTPUT:-$ROOT/.artifacts/ios-smoke/$(date -u +%Y%m%dT%H%M%SZ)}"
APP="$ROOT/src/PageCurl.Demo/bin/Release/net10.0-ios/iossimulator-arm64/PageCurl.Demo.app"
BUNDLE_ID="$(sed -n 's/^[[:space:]]*<ApplicationId>\([^<]*\)<\/ApplicationId>.*/\1/p' "$ROOT/src/PageCurl.Demo/PageCurl.Demo.csproj" | head -1)"
if [[ -z "$BUNDLE_ID" ]]; then
    echo "Could not read the demo ApplicationId." >&2
    exit 1
fi
mkdir -p "$OUTPUT"
WAS_BOOTED="$(xcrun simctl list devices --json | python3 -c 'import json,sys; d=json.load(sys.stdin); print(any(v["udid"] == sys.argv[1] and v["state"] == "Booted" for vs in d["devices"].values() for v in vs))' "$DEVICE")"
ORIGINAL_APPEARANCE=""
BOOT_REQUESTED=false
APP_STARTED=false
RECORDER_PID=""
TEMP_RECORDING=""
ORIGINAL_COMPANIONS="$(pgrep -f "idb_companion --udid $DEVICE" || true)"
cleanup() {
    if [[ -n "$RECORDER_PID" ]]; then kill -INT "$RECORDER_PID" >/dev/null 2>&1 || true; wait "$RECORDER_PID" || true; fi
    if [[ -n "$TEMP_RECORDING" ]]; then rm -f "$TEMP_RECORDING"; fi
    if [[ "$APP_STARTED" == true ]]; then xcrun simctl terminate "$DEVICE" "$BUNDLE_ID" >/dev/null 2>&1 || true; fi
    if [[ "$WAS_BOOTED" == "True" ]]; then
        if [[ -n "$ORIGINAL_APPEARANCE" ]]; then xcrun simctl ui "$DEVICE" appearance "$ORIGINAL_APPEARANCE" >/dev/null 2>&1 || true; fi
    elif [[ "$BOOT_REQUESTED" == true ]]; then
        xcrun simctl shutdown "$DEVICE" >/dev/null 2>&1 || true
    fi
    for companion in $(pgrep -f "idb_companion --udid $DEVICE" || true); do
        if ! printf '%s\n' "$ORIGINAL_COMPANIONS" | rg -qx "$companion"; then
            kill "$companion" >/dev/null 2>&1 || true
        fi
    done
}
trap cleanup EXIT

assert_demo_foreground() {
    if ! command -v idb >/dev/null 2>&1; then
        return 0
    fi

    for _ in 1 2 3 4 5; do
        local ui
        ui="$(idb ui describe-all --udid "$DEVICE" --json 2>/dev/null || true)"
        if echo "$ui" | rg -q '"AXLabel":"Page Curl Demo"' \
            && echo "$ui" | rg -q '"AXLabel":"Single"' \
            && echo "$ui" | rg -q '"AXLabel":"Spread"' \
            && echo "$ui" | rg -q '"AXLabel":"Content"' \
            && echo "$ui" | rg -q '"AXLabel":"Benchmark"' \
            && echo "$ui" | rg -q '"AXLabel":"Options"' \
            && ! echo "$ui" | rg -q '"AXLabel":"(↖|↗|↙|↘|‹|›|⌃  TOP EDGE  ⌃|⌄  BOTTOM EDGE  ⌄)"'; then
            return 0
        fi
        sleep 1
    done

    echo "The demo did not remain in the foreground after launch." >&2
    return 1
}

tap_label() {
    local label="$1"
    local ui frame values x y width height tap_x tap_y
    ui="$(idb ui describe-all --udid "$DEVICE" --json 2>/dev/null || true)"
    frame="$(echo "$ui" | jq -r --arg label "$label" '.. | objects | select(.AXLabel? == $label) | .AXFrame' | head -1)"
    if [[ -z "$frame" || "$frame" == "null" || "$frame" == "{{0, 0}, {0, 0}}" ]]; then
        echo "The '$label' control was not visible." >&2
        return 1
    fi

    values="$(echo "$frame" | tr -d '{}' | tr ',' ' ')"
    read -r x y width height <<< "$values"
    tap_x="$(awk -v x="$x" -v width="$width" 'BEGIN { printf "%d", x + width / 2 }')"
    tap_y="$(awk -v y="$y" -v height="$height" 'BEGIN { printf "%d", y + height / 2 }')"
    idb ui tap --udid "$DEVICE" --duration 0.2 "$tap_x" "$tap_y" >/dev/null
}

wait_for_label() {
    local label="$1"
    for _ in 1 2 3 4 5; do
        if idb ui describe-all --udid "$DEVICE" --json 2>/dev/null \
            | jq -e --arg label "$label" '.. | objects | select(.AXLabel? == $label)' >/dev/null; then
            return 0
        fi
        sleep 1
    done

    echo "The '$label' surface did not appear." >&2
    return 1
}

capture_mid_swipe() {
    local label="$1"
    local output_name="$2"
    local start_y_ratio="${3:-0.78}"
    local end_x_ratio="${4:-0.38}"
    local frame_time="${5:-2}"
    local ui frame values x y width height start_x start_y end_x end_y recording recorder_pid
    ui="$(idb ui describe-all --udid "$DEVICE" --json 2>/dev/null || true)"
    frame="$(echo "$ui" | jq -r --arg label "$label" '.. | objects | select(.AXLabel? == $label) | .AXFrame' | head -1)"
    if [[ -z "$frame" || "$frame" == "null" || "$frame" == "{{0, 0}, {0, 0}}" ]]; then
        echo "The '$label' page surface was not visible." >&2
        return 1
    fi

    values="$(echo "$frame" | tr -d '{}' | tr ',' ' ')"
    read -r x y width height <<< "$values"
    start_x="$(awk -v x="$x" -v width="$width" 'BEGIN { printf "%d", x + width * 0.94 }')"
    start_y="$(awk -v y="$y" -v height="$height" -v ratio="$start_y_ratio" 'BEGIN { printf "%d", y + height * ratio }')"
    end_x="$(awk -v x="$x" -v width="$width" -v ratio="$end_x_ratio" 'BEGIN { printf "%d", x + width * ratio }')"
    end_y="$(awk -v y="$y" -v height="$height" 'BEGIN { printf "%d", y + height * 0.42 }')"

    recording="$OUTPUT/${output_name%.png}.mov"
    TEMP_RECORDING="$recording"
    xcrun simctl io "$DEVICE" recordVideo --force "$recording" >/dev/null 2>&1 &
    recorder_pid=$!
    RECORDER_PID="$recorder_pid"
    sleep 1
    idb ui swipe --udid "$DEVICE" --duration 4 \
        "$start_x" "$start_y" "$end_x" "$end_y" >/dev/null
    sleep 1
    kill -INT "$recorder_pid"
    wait "$recorder_pid" || true
    RECORDER_PID=""
    ffmpeg -hide_banner -loglevel error -y -ss "$frame_time" -i "$recording" -frames:v 1 "$OUTPUT/$output_name"
    rm -f "$recording"
    TEMP_RECORDING=""
}

capture_feature_scenes() {
    if ! command -v idb >/dev/null 2>&1 \
        || ! command -v jq >/dev/null 2>&1 \
        || ! command -v ffmpeg >/dev/null 2>&1; then
        echo "Skipping feature-scene capture because idb, jq, or ffmpeg is unavailable."
        return 0
    fi

    tap_label "Options"
    wait_for_label "Select the stationary edge or pinned corner"
    wait_for_label "Page change threshold"
    wait_for_label "Enable flick gestures"
    wait_for_label "Enable page-turn haptic feedback"
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/options.png" >/dev/null
    tap_label "Close"

    tap_label "Spread"
    wait_for_label "Open spread"
    sleep 1
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/spread.png" >/dev/null
    capture_mid_swipe "Two-page spread. Drag the outer edge of either page." "spread-curl.png" 0.54

    # Content opens on View; its former Image kind is covered by Video below (D1).
    tap_label "Content"
    wait_for_label "Live content"
    tap_label "Options"
    wait_for_label "View"
    tap_label "View"
    tap_label "Close"
    wait_for_label "Increment the live content counter"
    tap_label "Increment the live content counter"
    wait_for_label "Live content updated"
    sleep 1
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/content-view.png" >/dev/null

    tap_label "Options"
    wait_for_label "Video"
    tap_label "Video"
    tap_label "Close"
    wait_for_label "Looping Big Buck Bunny excerpt with a still-image fallback"
    sleep 2
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/content-video.png" >/dev/null
    sleep 2
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/content-video-later.png" >/dev/null

    # The former Backside scene is Single's Page back (D1).
    tap_label "Single"
    wait_for_label "One page"
    tap_label "Options"
    wait_for_label "Page"
    tap_label "Page"
    tap_label "Close"
    sleep 1
    xcrun simctl io "$DEVICE" screenshot "$OUTPUT/backside.png" >/dev/null
    capture_mid_swipe "Single interactive page. Drag any free edge or corner." "backside-curl.png" 0.78 0.55 4.25

    tap_label "Options"
    wait_for_label "Mirror"
    tap_label "Mirror"
    tap_label "Close"
    wait_for_label "One page"
}

echo "Building the iOS simulator demo..."
dotnet build "$ROOT/src/PageCurl.Demo/PageCurl.Demo.csproj" -c Release -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64

if [[ ! -d "$APP" ]]; then
    echo "Expected app bundle was not produced: $APP" >&2
    exit 1
fi

echo "Booting simulator $DEVICE..."
BOOT_REQUESTED=true
xcrun simctl boot "$DEVICE" >/dev/null 2>&1 || true
perl -e 'alarm 120; exec @ARGV or die $!' xcrun simctl bootstatus "$DEVICE" -b
ORIGINAL_APPEARANCE="$(xcrun simctl ui "$DEVICE" appearance 2>/dev/null | tr '[:upper:]' '[:lower:]' || true)"
xcrun simctl install "$DEVICE" "$APP"
xcrun simctl ui "$DEVICE" appearance light
sleep 2
xcrun simctl terminate "$DEVICE" "$BUNDLE_ID" >/dev/null 2>&1 || true
APP_STARTED=true
xcrun simctl launch "$DEVICE" "$BUNDLE_ID"
assert_demo_foreground
# Let the first Skia surface finish its simulator compositor warm-up before capture.
sleep 10
xcrun simctl io "$DEVICE" screenshot "$OUTPUT/light.png"
xcrun simctl ui "$DEVICE" appearance dark
sleep 2
xcrun simctl terminate "$DEVICE" "$BUNDLE_ID" >/dev/null 2>&1 || true
xcrun simctl launch "$DEVICE" "$BUNDLE_ID"
assert_demo_foreground
sleep 10
xcrun simctl io "$DEVICE" screenshot "$OUTPUT/dark.png"
capture_feature_scenes

echo "Device: $DEVICE"
echo "Device record:"
xcrun simctl list devices | awk -v id="$DEVICE" 'index($0, id) && record == "" { record = $0 } END { print record }'
echo "App: $APP"
echo "Screenshots: $OUTPUT/light.png $OUTPUT/dark.png $OUTPUT/options.png $OUTPUT/spread.png $OUTPUT/spread-curl.png $OUTPUT/content-view.png $OUTPUT/content-video.png $OUTPUT/content-video-later.png $OUTPUT/backside.png $OUTPUT/backside-curl.png"
