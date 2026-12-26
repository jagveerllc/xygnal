#!/bin/sh
# Render static public metadata and a loading message.
# This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same.
# Keep the image read-only. Only the shell uses the tmpfs root, never the hashed assets.
set -eu
input=${1:-/usr/share/nginx/html/index.html}
output=${2:-/tmp/instance-shell}
mkdir -p "$output"
if [ -z "${INSTANCE_NAME:-}${INSTANCE_DESCRIPTION:-}${INSTANCE_FAVICON:-}${INSTANCE_SOCIAL_IMAGE:-}" ]; then
    cp "$input" "$output/index.html"
    exit 0
fi

# Avoid regex replacement strings and shell interpolation for operator values.
awk '
function escape(s, result, i, c) {
    result = ""
    for (i = 1; i <= length(s); i++) {
        c = substr(s, i, 1)
        if (c == "&") c = "&amp;"
        else if (c == "<") c = "&lt;"
        else if (c == ">") c = "&gt;"
        else if (c == "\"") c = "&quot;"
        result = result c
    }
    return result
}
function asset(s) {
    return s ~ /^\/[A-Za-z0-9_~.-]+(\/[A-Za-z0-9_~.-]+)*$/ && s !~ /\/\.\.?($|\/)/
}
function meta(key, value) {
    return "<meta property=\"" key "\" content=\"" value "\">"
}
{ html = html $0 ORS }
END {
    n = escape(ENVIRON["INSTANCE_NAME"])
    d = escape(ENVIRON["INSTANCE_DESCRIPTION"])
    icon = ENVIRON["INSTANCE_FAVICON"]
    image = ENVIRON["INSTANCE_SOCIAL_IMAGE"]
    origin = ENVIRON["INSTANCE_ORIGIN"]
    if (n != "") {
        sub(/<title[^>]*>[^<]*<\/title>/, "", html)
        extra = "<title>" n "</title>" meta("og:title", n) meta("og:site_name", n)
        extra = extra "<meta name=\"application-name\" content=\"" n "\">"
        # Angular replaces the placeholder on bootstrap. Never interpolate into a replacement string.
        root = index(html, "<app-root></app-root>")
        if (root) {
            start = root + length("<app-root>")
            loading = "<p role=\"status\" class=\"instance-loading\">Loading " n "…</p>"
            html = substr(html, 1, start - 1) loading substr(html, start)
        }
    }
    if (d != "") {
        sub(/<meta[[:space:]][^>]*name="description"[^>]*>/, "", html)
        extra = extra "<meta name=\"description\" content=\"" d "\">" meta("og:description", d)
    }
    if (asset(icon)) {
        gsub(/<link[[:space:]][^>]*rel="(icon|apple-touch-icon)"[^>]*>/, "", html)
        extra = extra "<link rel=\"icon\" href=\"" icon "\">"
    }
    if (asset(image) && origin ~ /^https:\/\/[A-Za-z0-9.-]+(:[0-9]+)?\/?$/) {
        sub(/\/$/, "", origin)
        extra = extra meta("og:image", origin image)
    }
    boundary = index(html, "</head>")
    if (!boundary) exit 1
    printf "%s%s%s", substr(html, 1, boundary - 1), extra, substr(html, boundary)
}' "$input" > "$output/index.html"
