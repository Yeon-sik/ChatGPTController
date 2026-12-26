#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
output="$PWD/../build/ios-device"
derived="$output/DerivedData"
if [[ -d /Applications/Xcode_16.4.app ]]; then
    export DEVELOPER_DIR=/Applications/Xcode_16.4.app/Contents/Developer
fi
xcodebuild -version
xcodebuild -quiet -project GPTController.xcodeproj -scheme GPTController \
    -configuration Release -destination 'generic/platform=iOS' -sdk iphoneos \
    -derivedDataPath "$derived" ARCHS=arm64 CODE_SIGNING_ALLOWED=NO \
    CODE_SIGNING_REQUIRED=NO CURRENT_PROJECT_VERSION="${GITHUB_RUN_NUMBER:-1}" build

app="$derived/Build/Products/Release-iphoneos/GPTController.app"
check_bundle() {
    local bundle="$1" expected="$2" plist="$1/Info.plist" executable
    executable="$(plutil -extract CFBundleExecutable raw -o - "$plist")"
    [[ "$(plutil -extract CFBundleIdentifier raw -o - "$plist")" == "$expected" ]]
    [[ "$(plutil -extract CFBundleSupportedPlatforms.0 raw -o - "$plist")" == iPhoneOS ]]
    [[ "$(xcrun lipo -archs "$bundle/$executable")" == arm64 ]]
    xcrun vtool -show-build "$bundle/$executable" | grep -E 'platform[[:space:]]+IOS[[:space:]]*$'
    [[ -f "$bundle/PrivacyInfo.xcprivacy" ]]
}
check_bundle "$app" com.yeonsik.chatgptcontroller.mobile
check_bundle "$app/PlugIns/FleetWidget.appex" com.yeonsik.chatgptcontroller.mobile.FleetWidget
[[ -z "$(find "$app" \( -name '*.mobileprovision' -o -name '_CodeSignature' \) -print)" ]]

stage="$(mktemp -d "$output/package.XXXXXX")"
mkdir "$stage/Payload"
ditto "$app" "$stage/Payload/GPTController.app"
cd "$output"
ipa=GPTController-iphoneos.ipa
ditto -c -k --norsrc --keepParent "$stage/Payload" "$ipa"
unzip -tq "$ipa"
shasum -a 256 "$ipa" > "$ipa.sha256"
