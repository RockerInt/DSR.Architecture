"""nuget.org v3 flat-container access for the release preflight (stdlib only).

Layout (the same for the live feed and for a local stub directory):
    <root>/<lower-id>/index.json                       {"versions": ["1.0.0", ...]}
    <root>/<lower-id>/<version>/<lower-id>.<version>.nupkg

Failure semantics (C.3: a wrong NEW could open the closure check):
    * index.json answers 404 (or does not exist in a stub)  -> never published (None)
    * every other failure (timeout, 5xx, other 4xx, bad JSON, missing stub root,
      listed version without a nupkg)                         -> FeedError (tool failure)
"""
from __future__ import annotations

import json
import os
import re
import shutil
import time
import urllib.error
import urllib.request
from typing import List, Optional, Tuple

LIVE_ROOT = "https://api.nuget.org/v3-flatcontainer"
ATTEMPTS = 3
TIMEOUT_SECONDS = 60
MAX_INDEX_BYTES = 8 * 1024 * 1024
MAX_PACKAGE_BYTES = 512 * 1024 * 1024
_VERSION_RE = re.compile(r"^(\d+(?:\.\d+){0,3})(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$")


class FeedError(Exception):
    """The feed could not be read reliably. Always a tool failure, never NEW."""


def normalize_version(version: str) -> str:
    """NuGet normalized version: no leading zeros, no zero 4th part, no build metadata, lowercase."""
    match = _VERSION_RE.match(version.strip())
    if not match:
        raise FeedError("unparseable version %r" % version)
    parts = [str(int(p)) for p in match.group(1).split(".")]
    while len(parts) < 3:
        parts.append("0")
    if len(parts) == 4 and parts[3] == "0":
        parts.pop()
    result = ".".join(parts)
    if match.group(2):
        result += "-" + match.group(2).lower()
    return result


def version_sort_key(version: str) -> Tuple:
    match = _VERSION_RE.match(version.strip())
    if not match:
        raise FeedError("unparseable version %r" % version)
    numbers = [int(p) for p in match.group(1).split(".")]
    while len(numbers) < 4:
        numbers.append(0)
    pre = match.group(2)
    if pre is None:
        return (tuple(numbers), 1, ())
    ids = tuple((0, int(x), "") if x.isdigit() else (1, 0, x.lower()) for x in pre.split("."))
    return (tuple(numbers), 0, ids)


class Feed:
    def __init__(self, root: Optional[str] = None) -> None:
        """root None = live nuget.org. Otherwise a local directory; http(s) is refused so
        that a stub run can never reach the network."""
        if root is None:
            self.root = LIVE_ROOT
            self.is_live = True
            return
        if re.match(r"^[A-Za-z][A-Za-z0-9+.-]*://", root):
            raise FeedError("a custom feed root must be a local directory, got a URL")
        if not os.path.isdir(root):
            raise FeedError("feed root directory does not exist: %s" % root)
        self.root = root
        self.is_live = False

    # -- index ----------------------------------------------------------------
    def versions(self, package_id: str) -> Optional[List[str]]:
        """Normalized versions, or None when the package was never published."""
        lower = package_id.lower()
        raw = self._fetch(lower + "/index.json", MAX_INDEX_BYTES, allow_missing=True)
        if raw is None:
            return None
        try:
            document = json.loads(raw.decode("utf-8"))
            listed = document["versions"]
            if not isinstance(listed, list):
                raise TypeError("versions is not a list")
            return [normalize_version(str(v)) for v in listed]
        except (ValueError, KeyError, TypeError, UnicodeDecodeError) as exc:
            raise FeedError("malformed index.json for %s: %s" % (package_id, exc))

    def has_version(self, package_id: str, version: str) -> bool:
        listed = self.versions(package_id)
        return listed is not None and normalize_version(version) in listed

    def latest(self, package_id: str) -> Optional[str]:
        """Highest stable version, else highest overall, else None."""
        listed = self.versions(package_id)
        if not listed:
            return None
        stable = [v for v in listed if "-" not in v]
        return max(stable or listed, key=version_sort_key)

    # -- download -------------------------------------------------------------
    def download(self, package_id: str, version: str, destination: str) -> str:
        lower = package_id.lower()
        normalized = normalize_version(version)
        relative = "%s/%s/%s.%s.nupkg" % (lower, normalized, lower, normalized)
        data = self._fetch(relative, MAX_PACKAGE_BYTES, allow_missing=False)
        assert data is not None
        with open(destination, "wb") as handle:
            handle.write(data)
        return destination

    # -- transport ------------------------------------------------------------
    def _fetch(self, relative: str, limit: int, allow_missing: bool) -> Optional[bytes]:
        if self.is_live:
            return self._fetch_http(self.root + "/" + relative, limit, allow_missing)
        path = os.path.join(self.root, *relative.split("/"))
        if not os.path.exists(path):
            if allow_missing:
                return None
            raise FeedError("not found in stub feed: %s" % relative)
        try:
            if os.path.getsize(path) > limit:
                raise FeedError("feed entry too large: %s" % relative)
            with open(path, "rb") as handle:
                return handle.read()
        except OSError as exc:
            raise FeedError("cannot read %s: %s" % (relative, exc))

    def _fetch_http(self, url: str, limit: int, allow_missing: bool) -> Optional[bytes]:
        last = "no attempt"
        for attempt in range(1, ATTEMPTS + 1):
            try:
                request = urllib.request.Request(url, headers={"User-Agent": "release-preflight"})
                with urllib.request.urlopen(request, timeout=TIMEOUT_SECONDS) as response:
                    data = response.read(limit + 1)
                if len(data) > limit:
                    raise FeedError("response too large: %s" % url)
                return data
            except urllib.error.HTTPError as exc:
                if exc.code == 404:
                    if allow_missing:
                        return None
                    raise FeedError("404 for %s" % url)
                last = "HTTP %d" % exc.code
                if exc.code < 500 and exc.code != 429:
                    raise FeedError("%s for %s" % (last, url))
            except (urllib.error.URLError, TimeoutError, ConnectionError, OSError) as exc:
                last = "%s: %s" % (type(exc).__name__, exc)
            if attempt < ATTEMPTS:
                time.sleep(2 ** attempt)
        raise FeedError("giving up on %s after %d attempts (%s)" % (url, ATTEMPTS, last))


def copy_into_stub(source_nupkg: str, stub_root: str, package_id: str, version: str) -> str:
    """Place a .nupkg into a stub feed directory and register it in index.json."""
    lower = package_id.lower()
    normalized = normalize_version(version)
    target_dir = os.path.join(stub_root, lower, normalized)
    os.makedirs(target_dir, exist_ok=True)
    target = os.path.join(target_dir, "%s.%s.nupkg" % (lower, normalized))
    shutil.copyfile(source_nupkg, target)
    index_path = os.path.join(stub_root, lower, "index.json")
    known: List[str] = []
    if os.path.exists(index_path):
        with open(index_path, "r", encoding="utf-8") as handle:
            known = json.load(handle)["versions"]
    if normalized not in known:
        known.append(normalized)
    with open(index_path, "w", encoding="utf-8") as handle:
        json.dump({"versions": known}, handle)
    return target
