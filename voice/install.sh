#!/bin/sh
# Downloads Wingmate's natural voices, Indonesian and English. Wingmate runs this after the user presses Download.
# Everything goes into one folder, so removing that folder removes the voice.
# Lines that start with "@" are progress for the small window: @<percent> <text>
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
to="${1:-$HOME/Library/Application Support/Wingmate/voice}"
[ "$(uname -s)-$(uname -m)" = Darwin-arm64 ] || { echo "@0 The natural voice needs a Mac with Apple silicon"; exit 3; }
say() { echo "@$1 $2"; }
model=https://huggingface.co/Supertone/supertonic-3/resolve/3cadd1ee6394adea1bd021217a0e650ede09a323
mkdir -p "$to/tmp" "$to/model/onnx" "$to/model/voice_styles"
# Checks the fingerprint, and continues a broken download.
get() { # url file sha256
  [ -f "$2" ] && [ "$(shasum -a 256 "$2" | cut -d' ' -f1)" = "$3" ] && return 0
  curl -fsSL --retry 5 --retry-delay 2 --retry-all-errors -C - -o "$2.part" "$1" || { rm -f "$2.part"; curl -fsSL --retry 5 -o "$2.part" "$1"; }
  [ "$(shasum -a 256 "$2.part" | cut -d' ' -f1)" = "$3" ] || { rm -f "$2.part"; echo "@0 A download was damaged. Try again"; exit 4; }
  mv "$2.part" "$2"
}
free=$(df -k "$to" | awk 'NR==2 {print $4}')
[ "$free" -gt 1500000 ] || { echo "@0 Not enough free space: 1.5 GB is needed during setup"; exit 5; }

say 2 "Getting the installer"
get https://files.pythonhosted.org/packages/4f/b6/53273f03693939d28b735d44d37dadd578187efefab8f91e1b3fdfb5dbfe/uv-0.14.0-py3-none-macosx_11_0_arm64.whl "$to/tmp/uv.whl" facb765f1064d5831935155ff350e181a691aeb57671edac3df03e4fc19c43ee
/usr/bin/unzip -qoj "$to/tmp/uv.whl" 'uv-0.14.0.data/scripts/uv' -d "$to/tmp"; chmod +x "$to/tmp/uv"
export UV_CACHE_DIR="$to/tmp/cache" UV_PYTHON_INSTALL_DIR="$to/python" UV_NO_CONFIG=1
say 5 "Getting Python"
[ -x "$to/env/bin/python" ] || "$to/tmp/uv" venv -q --python 3.12 --python-preference only-managed "$to/env"
say 10 "Getting the speech engine"
"$to/tmp/uv" pip install -q --python "$to/env/bin/python" --no-deps -r "$here/requirements.txt"

say 25 "Getting the voices"
while read -r sum f; do get "$model/$f" "$to/model/$f" "$sum"; done <<L
4099082b107a9d4029849ac76b89eca65e03732660969c2babe5bf308c7357f2 config.json
0d944a9110fed9a9602d60e0423a272903e7bd21ab060490774efc77c2275e9f LICENSE
42078d3aef1cd43ab43021f3c54f47d2d75ceb4e75f627f118890128b06a0d09 onnx/tts.json
9bf7346e43883a81f8645c81224f786d43c5b57f3641f6e7671a7d6c493cb24f onnx/unicode_indexer.json
c3eb91414d5ff8a7a239b7fe9e34e7e2bf8a8140d8375ffb14718b1c639325db onnx/duration_predictor.onnx
c7befd5ea8c3119769e8a6c1486c4edc6a3bc8365c67621c881bbb774b9902ff onnx/text_encoder.onnx
085de76dd8e8d5836d6ca66826601f615939218f90e519f70ee8a36ed2a4c4ba onnx/vocoder.onnx
bbdec6ee00231c2c742ad05483df5334cab3b52fda3ba38e6a07059c4563dbc2 voice_styles/F1.json
7c722c6a72707b1a77f035d67f0d1351ba187738e06f7683e8c72b1df3477fc6 voice_styles/F2.json
12f6ef2573baa2defa1128069cb59f203e3ab67c92af77b42df8a0e3a2f7c6ab voice_styles/F3.json
c2fa764c1225a76dfc3e2c73e8aa4f70d9ee48793860eb34c295fff01c2e032b voice_styles/F4.json
45966e73316415626cf41a7d1c6f3b4c70dbc1ba2bee5c1978ef0ce33244fc8d voice_styles/F5.json
e35604687f5d23694b8e91593a93eec0e4eca6c0b02bb8ed69139ab2ea6b0a5b voice_styles/M1.json
b76cbf62bac707c710cf0ae5aba5e31eea1a6339a9734bfae33ab98499534a50 voice_styles/M2.json
ea1ac35ccb91b0d7ecad533a2fbd0eec10c91513d8951e3b25fbba99954e159b voice_styles/M3.json
ca8eefad4fcd989c9379032ff3e50738adc547eeb5e221b82593a6d7b3bac303 voice_styles/M4.json
dd22b92740314321f8ae11c5e87f8dd60d060f15dd3a632b5adf77f471f77af2 voice_styles/M5.json
L
# The percentage follows the size of the largest file.
( while sleep 1; do s=$(stat -f %z "$to/model/onnx/vector_estimator.onnx.part" 2>/dev/null || echo 0); echo "@$((50 + s / 6000000)) Getting the voices"; done ) & watch=$!
trap 'kill $watch 2>/dev/null || true' EXIT
get "$model/onnx/vector_estimator.onnx" "$to/model/onnx/vector_estimator.onnx" 883ac868ea0275ef0e991524dc64f16b3c0376efd7c320af6b53f5b780d7c61c
kill $watch 2>/dev/null || true; wait $watch 2>/dev/null || true
cp "$here/speak.py" "$here/LICENSES.md" "$to/"
say 95 "Trying it out"
"$to/env/bin/python" "$to/speak.py" --try >/dev/null || { echo "@0 The voice was installed but did not speak"; exit 6; }
rm -rf "${to:?}/tmp"
touch "$to/done"
say 100 "Ready"
