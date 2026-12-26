"""Promote a complete release's existing digests. Run after all artifacts succeed.

This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same.
"""
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request


def request(method, path, version=None):
    data = json.dumps({"version": version}).encode() if version else None
    req = urllib.request.Request("https://artifactregistry.googleapis.com/v1/" + path,
                                 data=data, method=method, headers={
                                     "Authorization": "Bearer " + os.environ["TOKEN"],
                                     "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=30) as response:
        return json.loads(response.read() or b"{}")


def tags(package):
    result = {}
    query = {"pageSize": 1000}
    while True:
        page = request("GET", package + "/tags?" + urllib.parse.urlencode(query))
        for item in page.get("tags", []):
            result[item["name"].rsplit("/", 1)[1]] = item["version"]
        if not page.get("nextPageToken"):
            return result
        query["pageToken"] = page["nextPageToken"]


def semver(label):
    if re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", label):
        return tuple(map(int, label.split(".")))
    return None


def changes(snapshot, version):
    # Preflight the entire set before writing. Never infer ordering from upload time.
    minor = version.rsplit(".", 1)[0]
    result = []
    for alias in (minor, "latest"):
        pending = []
        superseded = False
        for package, labels in snapshot.items():
            target = labels[version]
            current = labels.get(alias)
            if target == current:
                continue
            if current:
                versions = [semver(tag) for tag, digest in labels.items()
                            if digest == current and semver(tag)]
                if not versions:
                    raise RuntimeError(f"{package}:{alias} has no exact release tag")
                if max(versions) >= semver(version):
                    superseded = True
            pending.append((package, alias, current, target))
        if not superseded:
            result.extend(pending)
    return result


def assign(package, alias, current, target):
    path = package + "/tags"
    if not target:
        request("DELETE", path + "/" + alias)
    elif current:
        request("PATCH", path + "/" + alias + "?updateMask=version", target)
    else:
        request("POST", path + "?tagId=" + alias, target)


def check_running(fetch, build_id, version):
    # Reject overlapping retries before the first writer creates an exact tag.
    # A previously completed writer is caught by the registry check below.
    current = fetch("/" + build_id)
    trigger = current.get("buildTriggerId")
    if not trigger:
        raise RuntimeError("release requires the repository's tag trigger")
    query = {"filter": f'trigger_id="{trigger}" AND (status="WORKING" OR status="QUEUED")'}
    while True:
        page = fetch("?" + urllib.parse.urlencode(query))
        for peer in page.get("builds", []):
            if peer["id"] != build_id and peer.get("substitutions", {}).get("TAG_NAME") == "v" + version:
                raise RuntimeError(f"another release of {version} is already running")
        if not page.get("nextPageToken"):
            return
        query["pageToken"] = page["nextPageToken"]


def fetch_build(suffix):
    base = "https://cloudbuild.googleapis.com/v1/projects/{}/locations/{}/builds".format(
        os.environ["PROJECT_ID"], os.environ["LOCATION"])
    req = urllib.request.Request(base + suffix, headers={"Authorization": "Bearer " + os.environ["TOKEN"]})
    with urllib.request.urlopen(req, timeout=30) as response:
        return json.load(response)


def preflight(packages, version):
    # Rebuilding even the same SHA can change a provenance digest and strand an
    # existing alias without its exact version. Never overwrite a partial release.
    for package in packages:
        try:
            request("GET", package + "/tags/" + version)
        except urllib.error.HTTPError as error:
            if error.code == 404:
                continue
            raise
        raise RuntimeError(f"{package}:{version} already exists. Inspect artifacts and use a new version.")


def promote(packages, version):
    if not semver(version):
        print("Pre-release, no floating tags")
        return

    # Atomic create in the first package serializes all releases of this product.
    # A killed builder leaves a visible lock. Never steal it on a timer.
    first = packages[0]
    digest = tags(first)[version]
    lock = first + "/tags"
    for attempt in range(12):
        try:
            request("POST", lock + "?tagId=release-alias-lock", digest)
            break
        except urllib.error.HTTPError as exc:
            if exc.code != 409 or attempt == 11:
                raise
            time.sleep(5)
    unlock = True
    try:
        plan = changes({pkg: tags(pkg) for pkg in packages}, version)
        applied = []
        try:
            for item in plan:
                assign(*item)
                applied.append(item)
        except Exception:
            # A partial rollback needs an operator to reconcile the aliases
            # before another writer may advance them.
            unlock = False
            for pkg, alias, old, new in reversed(applied):
                assign(pkg, alias, new, old)
            unlock = True
            raise
        print(f"Advanced {len(plan)} aliases for {version}")
    finally:
        if unlock:
            request("DELETE", lock + "/release-alias-lock")


if __name__ == "__main__":
    region, project = os.environ["REGISTRY"].rstrip("/").split("-docker.pkg.dev/")
    root = f"projects/{project}/locations/{region}/repositories/images/packages/"
    packages = [root + name for name in os.environ["RELEASE_IMAGES"].split()]
    if not packages:
        raise SystemExit("no release images configured")
    if sys.argv[1] == "--preflight":
        check_running(fetch_build, os.environ["BUILD_ID"], sys.argv[2])
        preflight(packages, sys.argv[2])
    else:
        promote(packages, sys.argv[1])
