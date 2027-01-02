#!/usr/bin/env bash
# Collects a Release build into one folder: package.sh <empty output folder>
set -euo pipefail
cd "$(dirname "$0")/.."
out=$1
packages=${NUGET_PACKAGES:-$HOME/.nuget/packages}

mkdir -p "$out/Mods"
cp Output/Release/SkyCoopClient.dll Output/Release/SkyCoopServer.dll "$out/Mods/"
cp LICENSE packaging/Install.ps1 "$out/"
sed -e "s|@REPO@|${GITHUB_REPOSITORY:-a local copy}|g" -e "s|@COMMIT@|$(git rev-parse HEAD)|" \
    packaging/README.txt > "$out/README.txt"

(cd "$out" && sha256sum Mods/*.dll > SHA256SUMS.txt)

# Players already have these, so only their hashes go in the zip.
(cd "$packages" && sha256sum \
    litenetlib/2.1.4/lib/netstandard2.1/LiteNetLib.dll \
    mono.nat/3.0.4/lib/net6.0/Mono.Nat.dll \
    openvoicesharp/1.0.3/lib/net6.0/OpenVoiceSharp.dll \
    opusdotnet/1.0.3/lib/netstandard2.0/OpusDotNet.dll \
    opusdotnet.opus.win-x64/1.3.1/runtimes/win-x64/native/opus.dll \
    webrtcvadsharp/1.3.2/lib/netstandard2.0/WebRtcVadSharp.dll \
    webrtcvadsharp/1.3.2/build/win-x64/native/WebRtcVad.dll \
    yellowdogman.rrnoise.net/0.1.6/lib/netstandard2.0/RNNoise.NET.dll \
    yellowdogman.rrnoise.net/0.1.6/runtimes/win-x64/native/rnnoise.dll \
    naudio.core/2.2.1/lib/netstandard2.0/NAudio.Core.dll \
    naudio.winmm/2.2.1/lib/netstandard2.0/NAudio.WinMM.dll) > "$out/LIBRARIES.txt"

cat "$out/SHA256SUMS.txt" "$out/LIBRARIES.txt"
