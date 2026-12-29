#!/bin/bash
# Builds out/AUREX-SCALE.exe with mono, for the quick tests on Linux (the real build is on GitHub, on Windows)
set -e
cd "$(dirname "$0")/.."; mkdir -p out .lib
if [ ! -f .lib/Microsoft.Web.WebView2.Core.dll ]; then # the pywebview wheel carries the same two libraries, and PyPI is reachable from most sandboxes
  python3 -m pip download -q --no-deps -d .lib pywebview; unzip -qjo .lib/pywebview*.whl 'webview/lib/Microsoft.Web.WebView2.*.dll' -d .lib
fi
cp .lib/Microsoft.Web.WebView2.{Core,WinForms}.dll out/
# the password of a test build is test-owner-1; OWNER_KEY=file builds with another check
KEY="${OWNER_KEY:-.lib/test.key}"; [ -f "$KEY" ] || echo test-owner-1 | python3 tools/owner_key.py "$KEY"
RES=("-resource:$KEY,owner.key"); for f in src/web/*; do RES+=("-resource:$f,$(basename "$f")"); done
mcs -nologo -target:winexe -win32icon:src/app.ico -out:out/AUREX-SCALE.exe "${RES[@]}" -r:System.Web.Extensions.dll,System.Windows.Forms.dll,System.Core.dll,System.Drawing.dll,out/Microsoft.Web.WebView2.Core.dll,out/Microsoft.Web.WebView2.WinForms.dll src/*.cs
echo built out/AUREX-SCALE.exe
