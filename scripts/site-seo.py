#!/usr/bin/env python3
"""Rebuild site/sitemap.xml and stamp the current app version into the site.

Run it after changing anything in site/ or cutting a release:
    python3 scripts/site-seo.py

- Every *.html page in site/ is picked up (index.html is "/"), plus llms.txt,
  llms-full.txt and every llm-content/*.md file, so a new page needs no edit here.
- A page with <meta name="robots" content="noindex"> is left out.
- lastmod comes from the file's last git commit, else its modified time.
- Images and videos hosted on the site (media/...) are listed for each page.
- softwareVersion in the JSON-LD and "Current version" in llms.txt are set
  from assets/Info.plist, so they never go stale after a release.
"""
import datetime
import html
import os
import plistlib
import re
import subprocess
import sys
import xml.dom.minidom

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SITE = os.path.join(ROOT, "site")
BASE = "https://www.tryveylit.com"

# (priority, changefreq) by kind of URL. Different values on purpose:
# a sitemap where everything is 1.0 tells crawlers nothing.
RULES = {
    "home": ("1.0", "daily"),
    "page": ("0.6", "monthly"),
    "llms": ("0.4", "monthly"),
    "llm-content": ("0.3", "monthly"),
}


def lastmod(path):
    rel = os.path.relpath(path, ROOT)
    try:
        out = subprocess.run(["git", "log", "-1", "--format=%cs", "--", rel],
                             cwd=ROOT, capture_output=True, text=True, timeout=10).stdout.strip()
    except Exception:
        out = ""
    # A file with uncommitted changes is newer than its last commit.
    try:
        dirty = subprocess.run(["git", "status", "--porcelain", "--", rel],
                               cwd=ROOT, capture_output=True, text=True, timeout=10).stdout.strip()
    except Exception:
        dirty = ""
    if out and not dirty:
        return out
    return datetime.date.fromtimestamp(os.path.getmtime(path)).isoformat()


def video_seconds(path):
    try:
        out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration",
                              "-of", "csv=p=0", path], capture_output=True, text=True, timeout=10).stdout
        return int(round(float(out.strip())))
    except Exception:
        return None


def media_for(page_html):
    """Images and videos on the page that live on this site."""
    images, videos = [], []
    og = re.search(r'<meta property="og:image" content="([^"]+)"', page_html)
    og_alt = re.search(r'<meta property="og:image:alt" content="([^"]+)"', page_html)
    title = re.search(r"<title>([^<]+)</title>", page_html)
    if og and og.group(1).startswith(BASE):
        images.append((og.group(1), html.unescape(title.group(1)) if title else "",
                       html.unescape(og_alt.group(1)) if og_alt else ""))
    for tag in re.findall(r"<video[^>]*>", page_html):
        src = re.search(r'src="([^"]+)"', tag)
        poster = re.search(r'poster="([^"]+)"', tag)
        label = re.search(r'aria-label="([^"]+)"', tag)
        if not (src and poster) or src.group(1).startswith("http"):
            continue
        videos.append({
            "content": f"{BASE}/{src.group(1).lstrip('/')}",
            "thumb": f"{BASE}/{poster.group(1).lstrip('/')}",
            "desc": html.unescape(label.group(1)) if label else "",
            "seconds": video_seconds(os.path.join(SITE, src.group(1))),
        })
    return images, videos


def entries():
    out = []
    for name in sorted(os.listdir(SITE)):
        path = os.path.join(SITE, name)
        if name.endswith(".html"):
            text = open(path, encoding="utf-8").read()
            if re.search(r'<meta name="robots" content="[^"]*noindex', text):
                continue
            if name in ("404.html", "500.html"):
                continue
            kind = "home" if name == "index.html" else "page"
            loc = f"{BASE}/" if kind == "home" else f"{BASE}/{name}"
            images, videos = media_for(text)
            out.append((loc, path, kind, images, videos))
        elif name in ("llms.txt", "llms-full.txt"):
            out.append((f"{BASE}/{name}", path, "llms", [], []))
    folder = os.path.join(SITE, "llm-content")
    if os.path.isdir(folder):
        for name in sorted(os.listdir(folder)):
            if name.endswith(".md"):
                out.append((f"{BASE}/llm-content/{name}", os.path.join(folder, name), "llm-content", [], []))
    return out


def build_sitemap():
    x = ['<?xml version="1.0" encoding="UTF-8"?>',
         '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"',
         '        xmlns:image="http://www.google.com/schemas/sitemap-image/1.1"',
         '        xmlns:video="http://www.google.com/schemas/sitemap-video/1.1">']
    esc = lambda s: html.escape(s, quote=True)
    rows = entries()
    for loc, path, kind, images, videos in rows:
        pri, freq = RULES[kind]
        x.append("  <url>")
        x.append(f"    <loc>{esc(loc)}</loc>")
        x.append(f"    <lastmod>{lastmod(path)}</lastmod>")
        x.append(f"    <changefreq>{freq}</changefreq>")
        x.append(f"    <priority>{pri}</priority>")
        for src, title, caption in images:
            x.append("    <image:image>")
            x.append(f"      <image:loc>{esc(src)}</image:loc>")
            if title:
                x.append(f"      <image:title>{esc(title)}</image:title>")
            if caption:
                x.append(f"      <image:caption>{esc(caption)}</image:caption>")
            x.append("    </image:image>")
        for v in videos:
            x.append("    <video:video>")
            x.append(f"      <video:thumbnail_loc>{esc(v['thumb'])}</video:thumbnail_loc>")
            x.append(f"      <video:title>{esc(v['desc'] or 'Veylit demo')}</video:title>")
            x.append(f"      <video:description>{esc(v['desc'] or 'Veylit demo')}</video:description>")
            x.append(f"      <video:content_loc>{esc(v['content'])}</video:content_loc>")
            if v["seconds"]:
                x.append(f"      <video:duration>{v['seconds']}</video:duration>")
            x.append("    </video:video>")
        x.append("  </url>")
    x.append("</urlset>")
    text = "\n".join(x) + "\n"
    xml.dom.minidom.parseString(text.encode())  # fails loudly if the XML is broken
    open(os.path.join(SITE, "sitemap.xml"), "w", encoding="utf-8").write(text)
    return rows


def stamp_version():
    with open(os.path.join(ROOT, "assets", "Info.plist"), "rb") as f:
        version = plistlib.load(f)["CFBundleShortVersionString"]
    changed = []
    for name, pattern, repl in [
        ("index.html", r'"softwareVersion": "[^"]*"', f'"softwareVersion": "{version}"'),
        ("llms.txt", r"Current version: [0-9.]+\.", f"Current version: {version}."),
    ]:
        path = os.path.join(SITE, name)
        text = open(path, encoding="utf-8").read()
        new = re.sub(pattern, repl, text)
        if new != text:
            open(path, "w", encoding="utf-8").write(new)
            changed.append(name)
    return version, changed


if __name__ == "__main__":
    version, changed = stamp_version()
    rows = build_sitemap()
    print(f"version {version}" + (f" (updated {', '.join(changed)})" if changed else ""))
    print(f"sitemap.xml: {len(rows)} URLs")
    sys.exit(0)
